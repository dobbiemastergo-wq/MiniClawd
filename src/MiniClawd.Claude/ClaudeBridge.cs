using System.Text;
using System.Text.RegularExpressions;
using MiniClawd.Brain;

namespace MiniClawd.Claude;

/// <summary>
/// Claude Code → Mini Clawd. Hook calls arrive on the <see cref="HookListener"/>; steps of the session he follows
/// go onto the event bus, and <see cref="Presence"/> tells the body about hats, buddies and clones.
/// </summary>
public sealed partial class ClaudeBridge : IDisposable
{
    private readonly EventBus _bus;
    private readonly HookListener _listener;

    public ClaudeSessions Sessions { get; } = new();

    public string? Problem => _listener.Problem;

    /// <summary>Every hook call that arrives (on the listener's thread), e.g. for a diagnostics log.</summary>
    public Action<HookCall, bool>? Seen { get; set; }

    public ClaudeBridge(EventBus bus, int port = HookListener.DefaultPort)
    {
        _bus = bus;
        _listener = new HookListener(OnHook, port);
    }

    public void Start() => _listener.Start();

    public ClaudePresence Presence() => Sessions.Presence(DateTimeOffset.Now);

    /// <summary>Handles one hook body (also used by tests and the debug window).</summary>
    public void OnHook(byte[] body)
    {
        if (HookCall.Parse(body) is not { } call) return;
        var now = DateTimeOffset.Now;
        var followed = Sessions.Record(call, now);
        Seen?.Invoke(call, followed);

        if (call.Event is "Stop" or "SessionStart" && call.TranscriptPath is { } transcript && Sessions.NeedsModel(call.SessionId) &&
            ModelFromTranscript(transcript) is { } model)
            Sessions.LearnModel(call.SessionId, model);

        if (!followed || HookEvents.PetEventType(call) is not { } type) return;
        var data = call.ToolName is { } tool ? new Dictionary<string, string> { ["tool"] = tool } : null;
        _bus.Publish(new PetEvent(type, now, data));
    }

    [GeneratedRegex("\"model\"\\s*:\\s*\"(claude-[a-z0-9.\\-]+)\"")]
    private static partial Regex ModelField();

    /// <summary>
    /// The newest model id near the end of a session transcript. Only the model name is taken; nothing else
    /// from the file is used or kept.
    /// </summary>
    public static string? ModelFromTranscript(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var take = (int)Math.Min(file.Length, 256 * 1024);
            file.Seek(-take, SeekOrigin.End);
            var buffer = new byte[take];
            file.ReadExactly(buffer);
            var matches = ModelField().Matches(Encoding.UTF8.GetString(buffer));
            return matches.Count > 0 ? matches[^1].Groups[1].Value : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public void Dispose() => _listener.Dispose();
}
