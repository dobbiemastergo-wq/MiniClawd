namespace MiniClawd.Brain;

/// <summary>
/// Something he can do, and when. <see cref="Move"/> is what the body plays (walk, dance, celebrate…);
/// several reactions can share one move.
/// </summary>
public sealed record Reaction(string Name, string Move)
{
    /// <summary>Event types that start it.</summary>
    public IReadOnlyList<string> Triggers { get; init; } = [];

    /// <summary>A combo: starts when every one of these was seen within <see cref="Catalogue.ComboWindow"/>.</summary>
    public IReadOnlyList<string> AllOf { get; init; } = [];

    /// <summary>Event types that end it early (or, with no <see cref="Duration"/>, at all).</summary>
    public IReadOnlyList<string> EndsOn { get; init; } = [];

    /// <summary>Event types that keep it going (its duration starts over) without starting it.</summary>
    public IReadOnlyList<string> ExtendOn { get; init; } = [];

    /// <summary>When it runs out of time (not when an event ends it), this reaction follows.</summary>
    public string? Then { get; init; }

    /// <summary>
    /// False for quick reactions (Claude's tool steps): the body skips the fetch-and-put-away staging of props.
    /// </summary>
    public bool Staged { get; init; } = true;

    /// <summary>0–100. A higher priority interrupts a lower one, if that one allows it.</summary>
    public int Priority { get; init; }

    /// <summary>After it starts, it can't start again for this long.</summary>
    public TimeSpan Cooldown { get; init; }

    /// <summary>How long it plays. Null: until one of <see cref="EndsOn"/> arrives (or <see cref="MaxDuration"/>).</summary>
    public TimeSpan? Duration { get; init; }

    /// <summary>A random extra 0…this added to <see cref="Duration"/>, so he isn't a metronome.</summary>
    public TimeSpan DurationSpread { get; init; }

    /// <summary>Safety net for reactions that wait for an ending event.</summary>
    public TimeSpan MaxDuration { get; init; } = TimeSpan.FromMinutes(10);

    public bool Interruptible { get; init; } = true;

    /// <summary>Mood variants this reaction has besides <c>normal</c> (see <see cref="MiniClawd.Brain.Variants"/>).</summary>
    public IReadOnlyList<string> Variants { get; init; } = [];

    /// <summary>
    /// Set for things he does on his own when nothing is going on: how much he feels like it, for a mood.
    /// </summary>
    public Func<Mood, double>? Boredom { get; init; }

    public bool IsCombo => AllOf.Count > 0;
}

/// <summary>How one event type pushes his mood, whether or not he reacts to it.</summary>
public sealed record MoodRule(string EventType, MoodNudge Nudge);

/// <summary>Everything the brain knows: reactions, mood rules and per-event-type cooldowns.</summary>
public sealed class Catalogue
{
    public IReadOnlyList<Reaction> Reactions { get; init; } = [];
    public IReadOnlyList<MoodRule> MoodRules { get; init; } = [];

    /// <summary>Once an event type has started a reaction, it can't start another for this long.</summary>
    public IReadOnlyDictionary<string, TimeSpan> EventCooldowns { get; init; } = new Dictionary<string, TimeSpan>();

    /// <summary>How close together the parts of a combo must be.</summary>
    public TimeSpan ComboWindow { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Every event type the catalogue mentions, for the debug window's poke menu.</summary>
    public IEnumerable<string> EventTypes =>
        Reactions.SelectMany(r => r.Triggers.Concat(r.AllOf).Concat(r.EndsOn).Concat(r.ExtendOn))
            .Concat(MoodRules.Select(m => m.EventType))
            .Concat(EventCooldowns.Keys)
            .Distinct()
            .Order(StringComparer.Ordinal);
}
