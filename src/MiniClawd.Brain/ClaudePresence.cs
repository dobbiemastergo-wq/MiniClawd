namespace MiniClawd.Brain;

/// <summary>What a Claude Code session (or subagent) is up to, as far as the pet can tell.</summary>
public enum WorkState { Idle, Thinking, Working, Waiting, Done, Failed }

/// <summary>A tiny companion: a session buddy or a subagent clone.</summary>
public sealed record Mini(string Id, string? Model, WorkState State, DateTimeOffset Since);

/// <summary>
/// Claude Code as the pet sees it: the model of the session he follows (his hat), the other running
/// sessions (buddies) and that session's running subagents (clones).
/// </summary>
public sealed record ClaudePresence(string? Model, IReadOnlyList<Mini> Buddies, IReadOnlyList<Mini> Clones)
{
    public static readonly ClaudePresence None = new(null, [], []);
}

/// <summary>The four model families and how they show.</summary>
public enum ModelFamily { None, Opus, Sonnet, Haiku, Fable }

public static class Models
{
    /// <summary>Opus, Sonnet, Haiku or Fable from a model id such as <c>claude-opus-5-5</c>.</summary>
    public static ModelFamily Family(string? model) =>
        model is null ? ModelFamily.None
        : model.Contains("opus", StringComparison.OrdinalIgnoreCase) ? ModelFamily.Opus
        : model.Contains("sonnet", StringComparison.OrdinalIgnoreCase) ? ModelFamily.Sonnet
        : model.Contains("haiku", StringComparison.OrdinalIgnoreCase) ? ModelFamily.Haiku
        : model.Contains("fable", StringComparison.OrdinalIgnoreCase) ? ModelFamily.Fable
        : ModelFamily.None;

    /// <summary>How fast he moves while working with a model: Opus slow and deliberate, Sonnet and Haiku snappy.</summary>
    public static double Tempo(ModelFamily family) => family switch
    {
        ModelFamily.Opus => 0.8,
        ModelFamily.Sonnet => 1.2,
        ModelFamily.Haiku => 1.3,
        _ => 1,
    };
}
