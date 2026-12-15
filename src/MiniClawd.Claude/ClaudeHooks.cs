using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MiniClawd.Claude;

/// <summary>
/// Adds Mini Clawd's hooks to Claude Code's user settings (<c>~/.claude/settings.json</c>) and takes them out
/// again. Each hook runs Windows' own curl in the background (<c>async</c>), posting the hook's JSON to the pet
/// on 127.0.0.1, so Claude never waits on him, even when he isn't running. No other setting changes, but the file
/// is written back as standard JSON: comments and custom spacing aren't kept (see <see cref="Reformats"/>).
/// curl rather than an <c>http</c> hook: http hooks can't run in the background, so Claude would wait on him.
/// </summary>
public static class ClaudeHooks
{
    /// <summary>The Claude Code hook events he listens to.</summary>
    public static readonly string[] Events =
    [
        "SessionStart", "SessionEnd", "UserPromptSubmit", "PreToolUse", "PostToolUse", "PostToolUseFailure",
        "PermissionRequest", "Notification", "Stop", "StopFailure", "SubagentStart", "SubagentStop",
        "PreCompact", "PostCompact", "PostModelSwitch",
    ];

    public const string Curl = @"C:\Windows\System32\curl.exe";

    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // keep paths and quotes readable
    };

    public static string DefaultSettingsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");

    /// <summary>The one hook entry added under every event.</summary>
    public static JsonObject HookEntry(int port = HookListener.DefaultPort) => new()
    {
        ["hooks"] = new JsonArray(new JsonObject
        {
            ["type"] = "command",
            ["command"] = Curl,
            ["args"] = new JsonArray("-s", "-m", "2", "-o", "NUL", "-H", "Content-Type: application/json",
                "--data-binary", "@-", HookListener.Url(port)),
            ["async"] = true,
            ["timeout"] = 5,
        }),
    };

    /// <summary>
    /// The settings text with the hooks added (unchanged if they're already there). Nothing of yours is replaced:
    /// an event whose value isn't a list is left as it is, and a "hooks" that isn't an object is refused.
    /// </summary>
    public static string WithHooks(string? settingsJson, int port = HookListener.DefaultPort)
    {
        var root = ParseObject(settingsJson);
        if (root.TryGetPropertyValue("hooks", out var existing) && existing is not (JsonObject or null))
            throw new FormatException("its \"hooks\" setting isn't an object.");
        var hooks = existing as JsonObject ?? new JsonObject();
        root["hooks"] = hooks;
        foreach (var evt in Events)
        {
            if (!hooks.TryGetPropertyValue(evt, out var value) || value is null) hooks[evt] = value = new JsonArray();
            if (value is JsonArray groups && !groups.Any(g => IsOurs(g, port))) groups.Add(HookEntry(port));
        }
        return root.ToJsonString(Pretty);
    }

    /// <summary>The settings text with every Mini Clawd hook taken out, and empty leftovers tidied away.</summary>
    public static string WithoutHooks(string? settingsJson, int port = HookListener.DefaultPort)
    {
        var root = ParseObject(settingsJson);
        if (root["hooks"] is not JsonObject hooks) return root.ToJsonString(Pretty);
        foreach (var (evt, value) in hooks.ToArray())
        {
            if (value is not JsonArray groups) continue;
            foreach (var g in groups.Where(g => IsOurs(g, port)).ToArray()) groups.Remove(g);
            if (groups.Count == 0) hooks.Remove(evt);
        }
        if (hooks.Count == 0) root.Remove("hooks");
        return root.ToJsonString(Pretty);
    }

    public static bool HasHooks(string? settingsJson, int port = HookListener.DefaultPort)
    {
        var root = ParseObject(settingsJson);
        return root["hooks"] is JsonObject hooks &&
               Events.All(e => hooks[e] is JsonArray groups && groups.Any(g => IsOurs(g, port)));
    }

    /// <summary>
    /// Whether writing the file back would also change how it looks (comments, spacing, key quoting), beyond
    /// the hooks themselves.
    /// </summary>
    public static bool Reformats(string? settingsJson) =>
        !string.IsNullOrWhiteSpace(settingsJson) &&
        ParseObject(settingsJson).ToJsonString(Pretty).ReplaceLineEndings("\n") != settingsJson.Trim().ReplaceLineEndings("\n");

    /// <summary>Writes the change, first backing up the file as it was right before it, next to it.</summary>
    public static void Write(string path, string newJson)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path)) File.Copy(path, path + ".before-miniclawd", overwrite: true);
        var temp = path + ".miniclawd-tmp";
        File.WriteAllText(temp, newJson + Environment.NewLine);
        File.Move(temp, path, overwrite: true);
    }

    public static string? Read(string path) => File.Exists(path) ? File.ReadAllText(path) : null;

    /// <summary>A hook group with his curl call in it. Anything else, of any shape, is someone else's.</summary>
    private static bool IsOurs(JsonNode? group, int port) =>
        group is JsonObject g && g["hooks"] is JsonArray handlers &&
        handlers.Any(h => h is JsonObject o && o["args"] is JsonArray args &&
                          args.Any(a => a is JsonValue v && v.TryGetValue<string>(out var s) && s == HookListener.Url(port)));

    private static JsonObject ParseObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new JsonObject();
        return JsonNode.Parse(json, documentOptions: new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        }) as JsonObject ?? throw new FormatException("settings.json isn't a JSON object.");
    }
}
