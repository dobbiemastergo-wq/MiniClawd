using System.Text.Json;
using MiniClawd.Brain;

namespace MiniClawd.Claude;

/// <summary>
/// The useful bits of one Claude Code hook call. Only these fields are read; prompts, tool inputs and
/// tool output are never looked at or kept.
/// </summary>
public sealed record HookCall(
    string Event,
    string SessionId,
    string? AgentId,
    string? ToolName,
    string? Model,
    string? NotificationType,
    bool Interrupted,
    string? TranscriptPath)
{
    public static HookCall? Parse(ReadOnlySpan<byte> json)
    {
        try
        {
            var reader = new Utf8JsonReader(json);
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            string? Str(string name) =>
                root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

            var evt = Str("hook_event_name");
            var session = Str("session_id");
            if (evt is null || session is null) return null;
            return new HookCall(
                evt,
                session,
                Str("agent_id"),
                Str("tool_name"),
                Str("model") ?? Str("to_model"),
                Str("notification_type"),
                root.TryGetProperty("is_interrupt", out var i) && i.ValueKind == JsonValueKind.True,
                Str("transcript_path"));
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>Turns hook calls into pet events (see the reactions in <see cref="DefaultCatalogue"/>).</summary>
public static class HookEvents
{
    /// <summary>The pet event for a hook call in the session he follows, or null when there's nothing to react to.</summary>
    public static string? PetEventType(HookCall call) => call.Event switch
    {
        "SessionStart" => "claude.session.start",
        "SessionEnd" => "claude.session.end",
        "UserPromptSubmit" => "claude.prompt",
        "PreToolUse" => $"claude.tool.{ToolKind(call.ToolName)}",
        "PostToolUse" => $"claude.tool.{ToolKind(call.ToolName)}.done",
        "PostToolUseFailure" => call.Interrupted ? "claude.stopped" : "claude.error",
        "PermissionRequest" => "claude.waiting",
        "Notification" => call.NotificationType is "permission_prompt" or "elicitation_dialog"
            or "elicitation_url_dialog" or "agent_needs_input" ? "claude.waiting" : null,
        "Stop" => "claude.done",
        "StopFailure" => "claude.error",
        "SubagentStart" => "claude.subagent.start",
        "SubagentStop" => "claude.subagent.stop",
        "PreCompact" => "claude.compact",
        "PostCompact" => "claude.compact.done",
        "PostModelSwitch" => "claude.model",
        _ => null,
    };

    /// <summary>What kind of step a tool is: read, edit, command, search, web or other.</summary>
    public static string ToolKind(string? tool)
    {
        if (tool is null) return "other";
        switch (tool)
        {
            case "Read" or "NotebookRead":
                return "read";
            case "Edit" or "Write" or "MultiEdit" or "NotebookEdit":
                return "edit";
            case "Bash" or "PowerShell" or "BashOutput" or "KillShell" or "Monitor":
                return "command";
            case "Grep" or "Glob" or "LS":
                return "search";
            case "WebFetch" or "WebSearch":
                return "web";
        }
        var lower = tool.ToLowerInvariant();
        return lower.Contains("browser") || lower.Contains("chrome") || lower.Contains("navigate") ||
               lower.Contains("fetch") || lower.Contains("web")
            ? "web"
            : "other";
    }
}
