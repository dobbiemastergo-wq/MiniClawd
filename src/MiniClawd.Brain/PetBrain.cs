namespace MiniClawd.Brain;

/// <summary>What he's doing now and why. <see cref="Id"/> stays the same when a reaction is extended.</summary>
public sealed record Choice(int Id, Reaction Reaction, string Variant, DateTimeOffset Start, DateTimeOffset Until, string Cause)
{
    public string Move => Reaction.Move;
}

public enum LogKind { Event, Start, Extend, Skip, End, Bored }

/// <summary>One line of the brain's diary, shown live in the debug window.</summary>
public sealed record BrainLog(DateTimeOffset Time, LogKind Kind, string Text);

/// <summary>
/// Picks one reaction at a time. Events come in through <see cref="Handle"/>; <see cref="Tick"/> lets
/// time pass (reactions end, mood drifts, boredom sets in). Not thread-safe: call it from one thread
/// (the pet's UI thread); sensors hand events over through the <see cref="EventBus"/>.
/// </summary>
public sealed class PetBrain
{
    public const int LogSize = 500;

    private readonly Catalogue _catalogue;
    private readonly Reaction[] _byPriority;
    private readonly Random _rng;
    private readonly Dictionary<string, DateTimeOffset> _reactionStarted = [], _typeTriggered = [], _lastSeen = [];
    private readonly Queue<BrainLog> _log = new();
    private DateTimeOffset _lastTick, _boredAt;
    private int _nextId;

    public Mood Mood { get; }
    public Choice? Current { get; private set; }
    public Catalogue Catalogue => _catalogue;

    /// <summary>
    /// 0 chill … 2 normal … 4 lively: cooldowns and the rests between things he does on his own are longer when
    /// he's chill and shorter when he's lively.
    /// </summary>
    public int Liveliness
    {
        get => _liveliness;
        set => _liveliness = Math.Clamp(value, 0, PetSettings.MaxLiveliness);
    }

    private int _liveliness = 2;
    private static readonly double[] CooldownScales = [3, 1.7, 1, 0.6, 0.35];
    private static readonly double[] RestScales = [4, 2, 1, 0.6, 0.35];

    /// <summary>
    /// Quiet hours: he still reacts to you (grabbing, coming back), to Claude Code and to the mic and camera, and
    /// to anything urgent (priority 80 and up); the rest of the PC he lets pass. On his own he only does calm
    /// things.
    /// </summary>
    public bool Quiet { get; set; }

    /// <summary>Event types he still reacts to in quiet hours, by prefix.</summary>
    public static readonly string[] QuietKeeps = ["pet.", "user.", "claude.", "camera.", "mic."];

    public const int QuietUrgent = 80;

    /// <summary>What he still does on his own in quiet hours.</summary>
    public static readonly string[] CalmMoves = [Moves.Sit, Moves.Sleep, Moves.Read, Moves.Look, Moves.Coffee, Moves.Music, Moves.Laptop];

    /// <summary>Every new diary line, as it happens.</summary>
    public event Action<BrainLog>? Logged;

    /// <summary>The last <see cref="LogSize"/> diary lines, oldest first.</summary>
    public IReadOnlyCollection<BrainLog> Log => _log;

    public PetBrain(Catalogue catalogue, DateTimeOffset now, Random? random = null)
    {
        _catalogue = catalogue;
        _byPriority = [.. catalogue.Reactions.OrderByDescending(r => r.Priority)];
        _rng = random ?? new Random();
        Mood = new Mood(now.Hour);
        _lastTick = now;
        _boredAt = now + Rest();
    }

    public void Handle(PetEvent e)
    {
        var now = e.Time;
        Write(now, LogKind.Event, e.Data is { Count: > 0 } d
            ? $"{e.Type}  {string.Join(", ", d.Select(kv => $"{kv.Key}={kv.Value}"))}"
            : e.Type);
        _lastSeen[e.Type] = now;

        foreach (var rule in _catalogue.MoodRules)
            if (rule.EventType == e.Type) Mood.Nudge(rule.Nudge);

        if (Current is { } ending && ending.Reaction.EndsOn.Contains(e.Type))
            End(now, $"after {e.Type}");
        else if (Current is { } going && going.Reaction.ExtendOn.Contains(e.Type) && going.Reaction.Duration is { } keep
                 && now + keep > going.Until)
            Current = going with { Until = now + keep };

        var typeReady = DateTimeOffset.MinValue;
        if (_catalogue.EventCooldowns.TryGetValue(e.Type, out var typeCooldown)
            && _typeTriggered.TryGetValue(e.Type, out var lastTriggered))
            typeReady = lastTriggered + typeCooldown * CooldownScales[_liveliness];
        var typeCooling = now < typeReady;

        Reaction? best = null;
        foreach (var r in _byPriority)
        {
            if (!Wants(r, e.Type, now)) continue;

            // More of what he's already doing (music keeps playing, so he keeps dancing).
            if (Current is { } cur && cur.Reaction == r)
            {
                if (r.Duration is { } dur && now + dur > cur.Until)
                {
                    Current = cur with { Until = now + dur };
                    Write(now, LogKind.Extend, $"{r.Name} keeps going");
                }
                return;
            }
            if (Quiet && r.Priority < QuietUrgent && !QuietKeeps.Any(e.Type.StartsWith))
            {
                Write(now, LogKind.Skip, $"{r.Name}: quiet hours");
                return;
            }
            if (typeCooling)
            {
                Write(now, LogKind.Skip, $"{e.Type} is cooling down ({Left(typeReady, now)} left)");
                return;
            }
            var cooldown = r.Cooldown * CooldownScales[_liveliness];
            if (_reactionStarted.TryGetValue(r.Name, out var started) && now - started < cooldown)
            {
                Write(now, LogKind.Skip, $"{r.Name} is cooling down ({Left(started + cooldown, now)} left)");
                continue;
            }
            best = r;
            break;
        }

        if (best is null) return;
        if (Current is { } busy && (!busy.Reaction.Interruptible || best.Priority <= busy.Reaction.Priority))
        {
            Write(now, LogKind.Skip, busy.Reaction.Interruptible
                ? $"{best.Name} ({best.Priority}) loses to {busy.Reaction.Name} ({busy.Reaction.Priority})"
                : $"{best.Name} waits: {busy.Reaction.Name} can't be interrupted");
            return;
        }

        _typeTriggered[e.Type] = now;
        Start(best, now, e.Type);
    }

    /// <summary>Lets time pass: ends finished reactions, drifts mood, and finds something to do when bored.</summary>
    public void Tick(DateTimeOffset now)
    {
        Mood.Drift((now - _lastTick).TotalSeconds, now.Hour);
        _lastTick = now;

        if (Current is { } cur && now >= cur.Until)
        {
            End(now, "done");
            if (cur.Reaction.Then is { } next && _catalogue.Reactions.FirstOrDefault(r => r.Name == next) is { } follow)
                Start(follow, now, $"after {cur.Reaction.Name}");
        }
        if (Current is null && now >= _boredAt) Bored(now);
    }

    /// <summary>Starts a reaction by name right now, whatever he's doing (the debug window's Do menu).</summary>
    public bool Force(string name, DateTimeOffset now)
    {
        var r = _catalogue.Reactions.FirstOrDefault(r => r.Name == name);
        if (r is null) return false;
        Start(r, now, "debug");
        return true;
    }

    /// <summary>Stops whatever he's doing (e.g. the debug window's Stop button).</summary>
    public void Stop(DateTimeOffset now)
    {
        if (Current is not null) End(now, "stopped");
    }

    private bool Wants(Reaction r, string type, DateTimeOffset now) =>
        r.Triggers.Contains(type)
        || (r.AllOf.Contains(type) && r.AllOf.All(part =>
            _lastSeen.TryGetValue(part, out var seen) && now - seen <= _catalogue.ComboWindow));

    private void Bored(DateTimeOffset now)
    {
        var options = _catalogue.Reactions.Where(r => r.Boredom is not null && (!Quiet || CalmMoves.Contains(r.Move)))
            .Select(r => (Reaction: r, Weight: Math.Max(0, r.Boredom!(Mood))))
            .Where(o => o.Weight > 0)
            .ToArray();
        var total = options.Sum(o => o.Weight);
        if (total <= 0)
        {
            _boredAt = now + Rest();
            return;
        }
        var pick = _rng.NextDouble() * total;
        foreach (var (r, w) in options)
        {
            pick -= w;
            if (pick > 0) continue;
            Start(r, now, "bored");
            return;
        }
        Start(options[^1].Reaction, now, "bored");
    }

    private void Start(Reaction r, DateTimeOffset now, string cause)
    {
        var mood = Mood.Variant;
        var variant = r.Variants.Contains(mood) ? mood : Variants.Normal;
        var length = r.Duration is { } d
            ? d + TimeSpan.FromSeconds(_rng.NextDouble() * r.DurationSpread.TotalSeconds)
            : r.MaxDuration;
        Current = new Choice(++_nextId, r, variant, now, now + length, cause);
        _reactionStarted[r.Name] = now;

        var flavour = variant == Variants.Normal ? "" : $" ({variant})";
        if (cause == "bored") Write(now, LogKind.Bored, $"{r.Name}{flavour}");
        else Write(now, LogKind.Start, $"{r.Name}{flavour}  ← {cause}, priority {r.Priority}");
    }

    private void End(DateTimeOffset now, string why)
    {
        Write(now, LogKind.End, $"{Current!.Reaction.Name} ends ({why})");
        Current = null;
        _boredAt = now + Rest();
    }

    /// <summary>A breather before boredom picks something; shorter when he's full of energy.</summary>
    private TimeSpan Rest() =>
        TimeSpan.FromSeconds((1.5 + _rng.NextDouble() * 4) * (1.5 - Mood.Energy) * RestScales[_liveliness] * (Quiet ? 2 : 1));

    private static string Left(DateTimeOffset until, DateTimeOffset now) => $"{(until - now).TotalSeconds:F1} s";

    private void Write(DateTimeOffset time, LogKind kind, string text)
    {
        var line = new BrainLog(time, kind, text);
        _log.Enqueue(line);
        while (_log.Count > LogSize) _log.Dequeue();
        Logged?.Invoke(line);
    }
}
