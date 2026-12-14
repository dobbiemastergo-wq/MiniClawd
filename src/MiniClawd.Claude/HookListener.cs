using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MiniClawd.Claude;

/// <summary>
/// A tiny HTTP endpoint on 127.0.0.1 that Claude Code's hooks post to. Loopback only; it answers every
/// request with an empty 204 so the hook finishes at once. Bodies are handed over raw and never stored.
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
                var (ok, body) = await ReadRequest(stream, timeout.Token).ConfigureAwait(false);
                await stream.WriteAsync(ok ? NoContent : NotFound, timeout.Token).ConfigureAwait(false);
                if (ok && body.Length > 0) _onHook(body);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or SocketException)
            {
                // A hook that gave up or a stray connection: nothing to do.
            }
        }
    }

    /// <summary>Reads "POST /hook" with a Content-Length body. Anything else is refused.</summary>
    internal static async Task<(bool Ok, byte[] Body)> ReadRequest(Stream stream, CancellationToken token)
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
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon > 0 && line[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                int.TryParse(line[(colon + 1)..].Trim(), out length);
        }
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

    private static int IndexOf(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle) => haystack.IndexOf(needle);

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _stop.Dispose();
    }
}
