namespace MiniClawd.Body;

public enum Activity { Idle, Walk, Sit, Sleep, Held, Airborne, Land }

public enum ParticleKind { Dust, Z }

/// <summary>Motion: refresh rate (capped). Busy: 30 fps. Calm: 10 fps.</summary>
public enum Pace { Motion, Busy, Calm }

public sealed class Particle
{
    public ParticleKind Kind;
    public double X, Y, VX, VY, Age, Life;
}

/// <summary>
/// Mini Clawd's body: position, physics, what he stands on, and his little idle life.
/// Everything is in physical screen pixels; <see cref="Scale"/> is screen pixels per sprite pixel,
/// so speeds and gravity are written per sprite pixel and multiplied by it.
/// </summary>
public sealed class Clawd
{
    // Tuning, in sprite pixels (per second, per second²).
    private const double Gravity = 900, HopSpeed = 140, PokeHopSpeed = 90, WalkSpeed = 14;
    private const double BounceAbove = 420, MaxThrow = 1400, SleepAfterSeconds = 120;
    private const double HalfWidth = 10, BodyHeight = 14; // around the feet, for walls and the ceiling

    private readonly World _world = new();
    private readonly Random _rng = new();
    private readonly ThrowTracker _drag = new();

    private Platform? _support;
    private Box? _supportFrame;
    private double _activityEnd, _nextBlink, _blinkUntil, _squintUntil, _nextLook, _nextZ, _nextScan;
    private double _walkTarget, _angleVelocity, _squashVelocity;
    private (double X, double Y) _grabCursor;
    private double _grabTime;
    private int _idleLook;
    private nint _self;

    public double X { get; private set; }
    public double Y { get; private set; }
    public double VX { get; private set; }
    public double VY { get; private set; }
    public int Scale { get; set; } = 3;
    public Activity Activity { get; private set; } = Activity.Airborne;
    public ClawdLook Look { get; private set; }

    /// <summary>Tilt in degrees (clockwise), around <see cref="Pivot"/> (screen px from his feet).</summary>
    public double Angle { get; private set; }
    public (double X, double Y) Pivot { get; private set; }

    /// <summary>Squash and stretch around his feet: 1 is normal; landing briefly makes him wide and flat.</summary>
    public double Squash { get; private set; }

    public List<Particle> Particles { get; } = [];

    public bool IsHeld => Activity == Activity.Held;

    /// <summary>How smooth he needs to be right now: flying and held get the full refresh rate.</summary>
    public Pace Pace =>
        Activity is Activity.Held or Activity.Airborne ? Pace.Motion
        : Activity is Activity.Walk or Activity.Land || Math.Abs(Angle) > 0.3 || Math.Abs(Squash) > 0.01 ||
          Particles.Exists(p => p.Kind == ParticleKind.Dust) ? Pace.Busy
        : Pace.Calm;

    public void Attach(nint self) => _self = self;

    /// <summary>Drop him in from above the bottom-right of the main screen.</summary>
    public void Spawn()
    {
        var area = Screen.PrimaryScreen!.WorkingArea;
        X = area.Right - area.Width * 0.15;
        Y = area.Top + area.Height * 0.25;
        VX = VY = 0;
        Angle = _angleVelocity = Squash = _squashVelocity = 0;
        Pivot = (0, 0);
        Particles.Clear();
        _support = null;
        Activity = Activity.Airborne;
        _nextScan = 0;
    }

    public void Update(double dt, double now, Point cursor)
    {
        LastNow = now;
        var u = (double)Scale;
        if (now >= _nextScan)
        {
            _world.Scan(_self, BodyHeight * u);
            _nextScan = now + Activity switch
            {
                Activity.Airborne => 0.15,
                Activity.Walk => 0.5,
                Activity.Sleep => 2,
                _ => 1,
            };
            CheckSupport();
        }

        switch (Activity)
        {
            case Activity.Held: UpdateHeld(now, cursor); break;
            case Activity.Airborne: UpdateAirborne(dt, now, u); break;
            default: UpdateGrounded(dt, now, u); break;
        }

        UpdateSprings(dt);
        UpdateParticles(dt, now, u);
        Look = ChooseLook(now, cursor, u);
    }

    // ---- Dragging -------------------------------------------------------------------------------

    public void Grab(double now, Point cursor)
    {
        Activity = Activity.Held;
        _support = null;
        VX = VY = 0;
        Pivot = (cursor.X - X, cursor.Y - Y);
        _grabCursor = (cursor.X, cursor.Y);
        _grabTime = now;
        _drag.Clear();
        _drag.Add(now, cursor.X, cursor.Y);
    }

    public void DragTo(double now, Point cursor) => _drag.Add(now, cursor.X, cursor.Y);

    public void Release(double now, Point cursor)
    {
        if (Activity != Activity.Held) return;
        var u = (double)Scale;
        _drag.Add(now, cursor.X, cursor.Y);
        var moved = Math.Abs(cursor.X - _grabCursor.X) + Math.Abs(cursor.Y - _grabCursor.Y);

        Activity = Activity.Airborne;
        _nextScan = 0; // windows may have moved while he was held
        if (moved < 4 && now - _grabTime < 0.3)
        {
            // A click, not a drag: a startled little hop.
            VX = 0;
            VY = -PokeHopSpeed * u;
            _squintUntil = now + 0.35;
            return;
        }

        var (vx, vy) = _drag.Velocity(now);
        var speed = Math.Sqrt(vx * vx + vy * vy);
        var max = MaxThrow * u;
        if (speed > max) { vx *= max / speed; vy *= max / speed; }
        VX = vx;
        VY = vy;
    }

    private void UpdateHeld(double now, Point cursor)
    {
        // The grab point stays exactly under the cursor; he swings around it.
        X = cursor.X - Pivot.X;
        Y = cursor.Y - Pivot.Y;
        _drag.Add(now, cursor.X, cursor.Y);
    }

    // ---- Flying ---------------------------------------------------------------------------------

    private void UpdateAirborne(double dt, double now, double u)
    {
        VY += Gravity * u * dt;
        VX *= 1 - 0.25 * dt;
        var nx = X + VX * dt;
        var ny = Y + VY * dt;

        var bounds = _world.VirtualBounds;
        double minX = bounds.Left + HalfWidth * u, maxX = bounds.Right - HalfWidth * u;
        if (nx < minX) { nx = minX; VX = Math.Abs(VX) * 0.5; }
        if (nx > maxX) { nx = maxX; VX = -Math.Abs(VX) * 0.5; }

        var top = _world.ScreenAt(nx, ny).Bounds.Top + BodyHeight * u;
        if (ny < top && VY < 0) { ny = top; VY = -VY * 0.3; }

        if (VY > 0)
        {
            var floor = _world.FloorAt(nx, Y);
            var hit = PlatformMath.FirstCrossed(_world.Platforms, nx, Y, ny);
            if (hit is null && ny >= floor.Y) hit = floor;
            if (hit is { } p)
            {
                ny = p.Y;
                if (VY > BounceAbove * u)
                {
                    VY = -VY * 0.35;
                    VX *= 0.6;
                    Dust(nx, ny, 3, u);
                }
                else
                {
                    X = nx;
                    Y = ny;
                    Land(p, now, u);
                    return;
                }
            }
        }
        X = nx;
        Y = ny;
    }

    private void Land(Platform p, double now, double u)
    {
        Activity = Activity.Land;
        _activityEnd = now + 0.4;
        _support = p;
        _supportFrame = p.Window != 0 ? World.Frame(p.Window) : null;
        var impact = Math.Clamp(VY / (BounceAbove * u), 0.3, 1);
        _squashVelocity = -6 * impact; // springs wide and flat, then back
        VX = VY = 0;
        Dust(X, Y, 5, u);
    }

    private void Fall()
    {
        Activity = Activity.Airborne;
        _support = null;
        _supportFrame = null;
        VY = Math.Max(VY, 0);
        _nextScan = 0;
    }

    // ---- On the ground --------------------------------------------------------------------------

    private void UpdateGrounded(double dt, double now, double u)
    {
        if (_support is not { } support) { Fall(); return; }

        // Ride the window he stands on; fall when it goes away.
        if (support.Window != 0)
        {
            if (World.Frame(support.Window) is not { } frame) { Fall(); return; }
            if (_supportFrame is { } old && (frame.Left != old.Left || frame.Top != old.Top))
            {
                var dx = frame.Left - old.Left;
                X += dx;
                Y = frame.Top;
                support = support with { Left = support.Left + dx, Right = support.Right + dx, Y = frame.Top };
                _support = support;
            }
            _supportFrame = frame;
        }

        if (!support.Contains(X)) { Fall(); return; }

        var sleepy = Native.UserIdleSeconds() > SleepAfterSeconds;
        switch (Activity)
        {
            case Activity.Land:
                if (now >= _activityEnd) StartIdle(now);
                break;

            case Activity.Idle:
                if (sleepy) StartSleep(now);
                else if (now >= _activityEnd) Decide(now, support, u);
                break;

            case Activity.Sit:
                if (sleepy) StartSleep(now);
                else if (now >= _activityEnd) StartIdle(now);
                break;

            case Activity.Walk:
                var step = WalkSpeed * u * dt;
                var dir = Math.Sign(_walkTarget - X);
                var bounds = _world.VirtualBounds;
                X = Math.Clamp(X + dir * Math.Min(step, Math.Abs(_walkTarget - X)),
                    bounds.Left + HalfWidth * u, bounds.Right - HalfWidth * u);
                if (Math.Abs(_walkTarget - X) < 0.5 || now >= _activityEnd) StartIdle(now);
                break;

            case Activity.Sleep:
                if (!sleepy) { StartIdle(now); Hop(u, 0.6); }
                break;
        }
    }

    private void Decide(double now, Platform support, double u)
    {
        var roll = _rng.NextDouble();
        if (roll < 0.45)
        {
            // Walk somewhere on this platform; now and then right off the edge, to explore.
            var half = HalfWidth * u;
            double target;
            if (_rng.NextDouble() < 0.12 && support.Window != 0)
                target = _rng.Next(2) == 0 ? support.Left - half : support.Right + half;
            else
            {
                var lo = support.Left + half;
                var hi = support.Right - half;
                if (hi <= lo) { StartIdle(now); return; }
                var reach = Math.Min(hi - lo, 120 * u);
                target = Math.Clamp(X + (_rng.NextDouble() * 2 - 1) * reach, lo, hi);
            }
            Activity = Activity.Walk;
            _walkTarget = target;
            _activityEnd = now + 20;
        }
        else if (roll < 0.6)
        {
            Activity = Activity.Sit;
            _activityEnd = now + 4 + _rng.NextDouble() * 8;
        }
        else if (roll < 0.7)
        {
            Hop(u, 1);
        }
        else
        {
            StartIdle(now);
        }
    }

    private void StartIdle(double now)
    {
        Activity = Activity.Idle;
        _activityEnd = now + 2 + _rng.NextDouble() * 5;
    }

    private void StartSleep(double now)
    {
        Activity = Activity.Sleep;
        _nextZ = now + 0.5;
    }

    private void Hop(double u, double strength)
    {
        Activity = Activity.Airborne;
        _support = null;
        VY = -HopSpeed * strength * u;
        _squashVelocity = 4 * strength; // a little stretch on take-off
    }

    /// <summary>After a rescan: is the edge he stands on still there and still visible?</summary>
    private void CheckSupport()
    {
        if (_support is not { } s || Activity is Activity.Held or Activity.Airborne) return;
        foreach (var p in _world.Platforms)
            if (p.Window == s.Window && Math.Abs(p.Y - Y) < 2 && p.Contains(X))
            {
                _support = p;
                return;
            }
        Fall();
    }

    // ---- Springs, particles, face ---------------------------------------------------------------

    private void UpdateSprings(double dt)
    {
        double target = Activity switch
        {
            Activity.Held => Math.Clamp(_drag.Velocity(LastNow).X * 0.02, -35, 35),
            Activity.Airborne => Math.Clamp(VX / Scale * 0.04, -15, 15),
            _ => 0,
        };
        // Under-damped: he swings past and wobbles a little before settling.
        _angleVelocity += ((target - Angle) * 160 - _angleVelocity * 12) * dt;
        Angle += _angleVelocity * dt;
        if (Activity is not (Activity.Held or Activity.Airborne) && Math.Abs(Angle) < 0.3 && Math.Abs(_angleVelocity) < 2)
        {
            Angle = _angleVelocity = 0;
            Pivot = (0, 0);
        }

        _squashVelocity += (-Squash * 220 - _squashVelocity * 14) * dt;
        Squash += _squashVelocity * dt;
        if (Math.Abs(Squash) < 0.01 && Math.Abs(_squashVelocity) < 0.05) Squash = _squashVelocity = 0;
    }

    private double LastNow { get; set; }

    private void UpdateParticles(double dt, double now, double u)
    {
        if (Activity == Activity.Sleep && now >= _nextZ)
        {
            Particles.Add(new Particle
            {
                Kind = ParticleKind.Z, X = X + 6 * u, Y = Y - 14 * u,
                VX = 3 * u, VY = -6 * u, Life = 2.4,
            });
            _nextZ = now + 1.6;
        }

        for (var i = Particles.Count - 1; i >= 0; i--)
        {
            var p = Particles[i];
            p.Age += dt;
            if (p.Age >= p.Life) { Particles.RemoveAt(i); continue; }
            if (p.Kind == ParticleKind.Dust) p.VY += 60 * u * dt;
            p.X += p.VX * dt + (p.Kind == ParticleKind.Z ? Math.Sin(p.Age * 3) * 2 * u * dt : 0);
            p.Y += p.VY * dt;
        }
    }

    private void Dust(double x, double y, int count, double u)
    {
        for (var i = 0; i < count; i++)
        {
            var side = i % 2 == 0 ? -1 : 1;
            Particles.Add(new Particle
            {
                Kind = ParticleKind.Dust,
                X = x + side * (4 + _rng.NextDouble() * 5) * u,
                Y = y - u,
                VX = side * (10 + _rng.NextDouble() * 18) * u,
                VY = -(6 + _rng.NextDouble() * 10) * u,
                Life = 0.35 + _rng.NextDouble() * 0.2,
            });
        }
    }

    private ClawdLook ChooseLook(double now, Point cursor, double u)
    {
        if (now >= _nextBlink)
        {
            _blinkUntil = now + 0.12;
            _nextBlink = now + 2 + _rng.NextDouble() * 4;
        }

        var arms = ArmPose.Out;
        var legs = LegPose.Stand;
        switch (Activity)
        {
            case Activity.Held:
                arms = ArmPose.Up;
                legs = (int)(now / 0.12) % 2 == 0 ? LegPose.Dangle1 : LegPose.Dangle2;
                break;
            case Activity.Airborne:
                arms = ArmPose.Up;
                legs = LegPose.Dangle1;
                break;
            case Activity.Land:
                legs = now < _activityEnd - 0.25 ? LegPose.Splay : LegPose.Stand;
                break;
            case Activity.Walk:
                legs = (int)(now / 0.16) % 2 == 0 ? LegPose.Walk1 : LegPose.Walk2;
                break;
            case Activity.Sit:
            case Activity.Sleep:
                arms = ArmPose.Down;
                legs = LegPose.Tuck;
                break;
        }

        var eyes = Activity switch
        {
            Activity.Sleep => EyeStyle.Closed,
            _ when now < _squintUntil => EyeStyle.Closed,
            Activity.Held => EyeStyle.Wide,
            Activity.Airborne when Math.Abs(VY) > 200 * u || Math.Abs(VX) > 300 * u => EyeStyle.Wide,
            _ when now < _blinkUntil => EyeStyle.Blink,
            _ => EyeStyle.Open,
        };

        // Eyes: where he's walking, else at the cursor when it's near, else a lazy look around.
        int lookX, lookY = 0;
        var ex = cursor.X - X;
        var ey = cursor.Y - (Y - 10 * u);
        if (Activity == Activity.Walk) lookX = Math.Sign(_walkTarget - X);
        else if (ex * ex + ey * ey < 160 * 160 * u * u)
        {
            lookX = ex < -12 * u ? -1 : ex > 12 * u ? 1 : 0;
            lookY = ey < -8 * u ? -1 : 0;
        }
        else
        {
            if (now >= _nextLook)
            {
                _idleLook = _rng.Next(5) switch { 0 => -1, 1 => 1, _ => 0 };
                _nextLook = now + 2 + _rng.NextDouble() * 4;
            }
            lookX = _idleLook;
        }

        return new ClawdLook(arms, legs, eyes, lookX, lookY);
    }
}
