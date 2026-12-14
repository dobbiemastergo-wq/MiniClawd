namespace MiniClawd.Sensors;

/// <summary>
/// Turns raw mouse input into moments: a fast flick, a wiggle, rage clicking, a drag-select, lots of scrolling.
/// Positions are in screen pixels, times in seconds. Nothing is stored beyond the last second or two.
/// </summary>
public sealed class MouseMeter
{
    public const double FlickSpeed = 5000; // px/s
    private const double SpeedWindow = 0.1, WiggleLeg = 15, WiggleWindow = 1.5, RageWindow = 1.2, RageRadius = 50;
    private const int WiggleTurns = 6, RageClicks = 4, ScrollNotches = 15;

    private double _windowStart = double.NaN, _distance, _lastFlick = double.MinValue;
    private int _lastX, _lastY;
    private bool _hasLast;

    private int _direction;
    private double _leg;
    private readonly Queue<double> _turns = new();

    private readonly Queue<(double T, int X, int Y)> _clicks = new();
    private (double T, int X, int Y)? _press;
    private double _dragFarthest;

    private readonly Queue<(double T, int Notches)> _wheel = new();
    private double _lastScroll = double.MinValue;

    public IReadOnlyList<string> Move(int x, int y, double t)
    {
        if (!_hasLast)
        {
            (_lastX, _lastY, _hasLast, _windowStart) = (x, y, true, t);
            return [];
        }
        int dx = x - _lastX, dy = y - _lastY;
        (_lastX, _lastY) = (x, y);
        _distance += Math.Sqrt(dx * dx + dy * dy);
        if (_press is { } p) _dragFarthest = Math.Max(_dragFarthest, Math.Abs(x - p.X) + Math.Abs(y - p.Y));

        List<string>? events = null;
        if (t - _windowStart >= SpeedWindow)
        {
            var speed = _distance / (t - _windowStart);
            (_distance, _windowStart) = (0, t);
            if (speed >= FlickSpeed && t - _lastFlick >= 2)
            {
                _lastFlick = t;
                (events ??= []).Add("mouse.fast");
            }
        }

        // Wiggle: the horizontal direction flips back and forth quickly.
        if (dx != 0)
        {
            var dir = Math.Sign(dx);
            if (dir == _direction) _leg += Math.Abs(dx);
            else
            {
                if (_direction != 0 && _leg >= WiggleLeg)
                {
                    _turns.Enqueue(t);
                    while (_turns.Count > 0 && t - _turns.Peek() > WiggleWindow) _turns.Dequeue();
                    if (_turns.Count >= WiggleTurns)
                    {
                        _turns.Clear();
                        (events ??= []).Add("mouse.wiggle");
                    }
                }
                _direction = dir;
                _leg = Math.Abs(dx);
            }
        }
        return events ?? (IReadOnlyList<string>)[];
    }

    public IReadOnlyList<string> Button(bool left, bool down, int x, int y, double t)
    {
        if (!left) return [];
        if (down)
        {
            _press = (t, x, y);
            _dragFarthest = 0;
            _clicks.Enqueue((t, x, y));
            while (_clicks.Count > 0 && t - _clicks.Peek().T > RageWindow) _clicks.Dequeue();
            var first = _clicks.Peek();
            if (_clicks.Count >= RageClicks && _clicks.All(c => Math.Abs(c.X - first.X) + Math.Abs(c.Y - first.Y) <= RageRadius))
            {
                _clicks.Clear();
                return ["mouse.rageclick"];
            }
            return [];
        }
        var press = _press;
        _press = null;
        return press is { } p && _dragFarthest >= 60 && t - p.T >= 0.15 ? ["mouse.dragselect"] : [];
    }

    /// <summary>A wheel turn; <paramref name="delta"/> is in Windows units (120 per notch).</summary>
    public IReadOnlyList<string> Wheel(int delta, double t)
    {
        _wheel.Enqueue((t, Math.Max(1, Math.Abs(delta) / 120)));
        while (_wheel.Count > 0 && t - _wheel.Peek().T > 2) _wheel.Dequeue();
        if (_wheel.Sum(w => w.Notches) < ScrollNotches || t - _lastScroll < 5) return [];
        _lastScroll = t;
        _wheel.Clear();
        return ["mouse.scroll.fast"];
    }
}
