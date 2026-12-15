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
    /// from the file is used or kept. The path comes from the hook call, so only a session transcript in Claude
    /// Code's own projects folder is opened (see <see cref="IsTranscriptPath"/>).
    /// </summary>
    public static string? ModelFromTranscript(string path) => ModelFromTranscript(path, TranscriptFolders());

    internal static string? ModelFromTranscript(string path, IEnumerable<string> folders)
    {
        if (!IsTranscriptPath(path, folders)) return null;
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

    /// <summary>Where Claude Code keeps session transcripts: ~/.claude/projects, or under CLAUDE_CONFIG_DIR.</summary>
    public static IEnumerable<string> TranscriptFolders()
    {
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");
        if (Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } config)
            yield return Path.Combine(config, "projects");
    }

    /// <summary>
    /// Whether a path is a session transcript he may open: a plain local path (no network share, no device path,
    /// no ".." tricks, no alternate stream) to a .jsonl file inside one of <paramref name="folders"/>, and not a link.
    /// </summary>
    internal static bool IsTranscriptPath(string path, IEnumerable<string> folders)
    {
        if (!IsLocalPath(path) || !path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)) return false;
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
        if (!IsLocalPath(full)) return false;

        foreach (var folder in folders)
        {
            if (!IsLocalPath(folder)) continue;
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                return new FileInfo(full).LinkTarget is null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
        return false;
    }

    /// <summary>"C:\…" and nothing fancier: not \\server\share, \\?\ or \\.\ paths, no stream or device colons.</summary>
    private static bool IsLocalPath(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/' &&
        path.IndexOf(':', 2) < 0 && path.IndexOf('\0') < 0;

    public void Dispose() => _listener.Dispose();
}
