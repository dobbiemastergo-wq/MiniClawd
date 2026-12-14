namespace MiniClawd.Body;

/// <summary>Remembers recent drag positions and turns the last ~100 ms into a throw velocity.</summary>
public sealed class ThrowTracker(double windowSeconds = 0.1)
{
    private readonly Queue<(double T, double X, double Y)> _samples = new();

    public void Clear() => _samples.Clear();

    public void Add(double t, double x, double y)
    {
        _samples.Enqueue((t, x, y));
        while (_samples.Count > 2 && _samples.Peek().T < t - windowSeconds * 2) _samples.Dequeue();
    }

    /// <summary>Pixels per second over the samples no older than the window; zero if there isn't enough to tell.</summary>
    public (double X, double Y) Velocity(double now)
    {
        (double T, double X, double Y)? first = null, last = null;
        foreach (var s in _samples)
        {
            if (s.T < now - windowSeconds) continue;
            first ??= s;
            last = s;
        }
        if (first is not { } a || last is not { } b || b.T - a.T < 0.015) return (0, 0);
        return ((b.X - a.X) / (b.T - a.T), (b.Y - a.Y) / (b.T - a.T));
    }
}
