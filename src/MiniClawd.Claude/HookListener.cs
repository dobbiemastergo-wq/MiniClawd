using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MiniClawd.Claude;

/// <summary>
/// A tiny HTTP endpoint on 127.0.0.1 that Claude Code's hooks post to. Loopback only; it answers a hook with an
/// empty 204 so the hook finishes at once. Bodies are handed over raw and never stored.
/// Only Claude Code's hooks (curl on this PC) get through, never a web page: a browser can't send
/// <c>application/json</c> to another site without asking first (and the 404 here says no), and it always adds an
/// Origin (and Sec-Fetch-*) header, which is refused. The Host must be exactly 127.0.0.1:port, so a website can't
/// point its own domain name at this PC to look local (DNS rebinding).
/// </summary>
public sealed class HookListener : IDisposable
{
    public const int DefaultPort = 47321;
    private const int MaxBody = 8 * 1024 * 1024, MaxHeader = 16 * 1024;
    private static readonly byte[] NoContent = "HTTP/1.1 204 No Content\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray();
    private static readonly byte[] NotFound = "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray();

    private readonly TcpListener _listener;
    private readonly Action<byte[]> _onHook;
    private readonly CancellationTokenSource _stop = new();

    public int Port { get; }

    /// <summary>Why it isn't listening (port taken, …), or null when it is.</summary>
    public string? Problem { get; private set; }

    public HookListener(Action<byte[]> onHook, int port = DefaultPort)
    {
        _onHook = onHook;
        Port = port;
        _listener = new TcpListener(IPAddress.Loopback, port);
    }

    public static string Url(int port = DefaultPort) => $"http://127.0.0.1:{port}/hook";

    public void Start()
    {
        try
        {
            _listener.Start();
            _ = AcceptLoop(_stop.Token);
        }
        catch (SocketException e)
        {
            Problem = $"Can't listen on port {Port}: {e.SocketErrorCode}";
        }
    }

    private async Task AcceptLoop(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(stop).ConfigureAwait(false);
            }
            catch (Exception) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (SocketException)
            {
                continue;
            }
            _ = Serve(client, stop);
        }
    }

    private async Task Serve(TcpClient client, CancellationToken stop)
    {
        using (client)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var stream = client.GetStream();
                var (ok, body) = await ReadRequest(stream, timeout.Token, Port).ConfigureAwait(false);
                await stream.WriteAsync(ok ? NoContent : NotFound, timeout.Token).ConfigureAwait(false);
                if (ok && body.Length > 0) _onHook(body);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or SocketException)
            {
                // A hook that gave up or a stray connection: nothing to do.
            }
        }
    }

    /// <summary>
    /// Reads "POST /hook" with a JSON body, as Claude Code's hooks send it. Anything else is refused: other paths,
    /// other content types, anything from a browser (Origin or Sec-Fetch-* headers) and any Host but 127.0.0.1:port.
    /// </summary>
    internal static async Task<(bool Ok, byte[] Body)> ReadRequest(Stream stream, CancellationToken token, int port = DefaultPort)
    {
        var buffer = new byte[MaxHeader];
        var filled = 0;
        int headerEnd;
        while ((headerEnd = IndexOf(buffer.AsSpan(0, filled), "\r\n\r\n"u8)) < 0)
        {
            if (filled == buffer.Length) return (false, []);
            var n = await stream.ReadAsync(buffer.AsMemory(filled), token).ConfigureAwait(false);
            if (n == 0) return (false, []);
            filled += n;
        }

        var head = Encoding.ASCII.GetString(buffer, 0, headerEnd);
        var lines = head.Split("\r\n");
        var request = lines[0].Split(' ');
        if (request.Length < 2 || request[0] != "POST" || request[1] != "/hook") return (false, []);

        var length = 0;
        string? host = null, type = null;
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (name.Equals("Origin", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Sec-Fetch-", StringComparison.OrdinalIgnoreCase)) return (false, []); // a browser
            if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) int.TryParse(value, out length);
            else if (name.Equals("Host", StringComparison.OrdinalIgnoreCase)) host = host is null ? value : ""; // two Hosts: no
            else if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) type = value;
        }
        if (host != $"127.0.0.1:{port}" || !IsJson(type)) return (false, []);
        if (length <= 0 || length > MaxBody) return (length == 0, []);

        var body = new byte[length];
        var already = Math.Min(filled - headerEnd - 4, length);
        Array.Copy(buffer, headerEnd + 4, body, 0, already);
        var got = already;
        while (got < length)
        {
            var n = await stream.ReadAsync(body.AsMemory(got), token).ConfigureAwait(false);
            if (n == 0) return (false, []);
            got += n;
        }
        return (true, body);
    }

    /// <summary>"application/json", maybe with parameters such as "; charset=utf-8".</summary>
    private static bool IsJson(string? contentType) =>
        contentType?.Split(';')[0].Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase) == true;

    private static int IndexOf(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle) => haystack.IndexOf(needle);

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _stop.Dispose();
    }
}
