using MiniClawd.Brain;

namespace MiniClawd.Body;

public enum Activity { Idle, Walk, Sit, Sleep, Held, Airborne, Land }

public enum ParticleKind { Dust, Z, Confetti, Heart, Sweat, Spark, Star, Puff, Note, Bubble, Thought }

/// <summary>Motion: refresh rate (capped). Busy: 30 fps. Calm: 10 fps.</summary>
public enum Pace { Motion, Busy, Calm }

public sealed class Particle
{
    public ParticleKind Kind;
    public double X, Y, VX, VY, Age, Life;

    /// <summary>Palette colour for confetti; orbit centre and phase for dizzy stars.</summary>
    public uint Colour;
    public double CX, CY, Phase;
}

/// <summary>
/// Mini Clawd's body: position, physics, what he stands on, and the moves the brain asks for
/// (<see cref="Perform"/>). Everything is in physical screen pixels; <see cref="Scale"/> is screen pixels per
/// sprite pixel, so speeds and gravity are written per sprite pixel and multiplied by it.
/// </summary>
public sealed class Clawd
{
    // Tuning, in sprite pixels (per second, per second²).
    private const double Gravity = 900, HopSpeed = 140, PokeHopSpeed = 90, WalkSpeed = 14;
    private const double BounceAbove = 420, MaxThrow = 1400, ThrownAbove = 150;
    private const double HalfWidth = 10, BodyHeight = 14; // around the feet, for walls and the ceiling

    // Swinging legs while he's held or flying: each tip is a pendulum hanging from its hip.
    private const double LegLength = 3, LegGravity = 1400, LegDamping = 2.2;

    /// <summary>Activities he turns three-quarters for, toward a side-view prop.</summary>
    private static readonly HashSet<string> TurnedMoves = [Moves.Laptop, Moves.Read, Moves.Coffee, Moves.Game];

    private static readonly HashSet<string> SittingMoves =
        [Moves.Sit, Moves.Read, Moves.Laptop, Moves.Coffee, Moves.Music, Moves.Game];

    private static readonly HashSet<string> CalmMoves =
        [Moves.Idle, Moves.Look, Moves.Sit, Moves.Sleep, Moves.Shy, Moves.Held, Moves.Walk, Moves.Explore, Moves.Hop,
         Moves.Read, Moves.Laptop, Moves.Game, Moves.Think, Moves.Impatient];

    private readonly World _world = new();
    private readonly Random _rng = new();
    private readonly ThrowTracker _drag = new();
    private readonly uint[] _confetti;

    private Platform? _support, _grabSupport;
    private Box? _supportFrame, _grabFrame;
    private double _activityEnd, _nextBlink, _blinkUntil, _squintUntil, _nextLook, _nextZ, _nextScan;
    private double _walkTarget, _angleVelocity, _squashVelocity, _squashTarget, _moveAngle;
    private (double X, double Y) _grabCursor, _grabSpot;
    private double _grabTime;
    private bool _grabbedGrounded, _reportLanding;
    private int _idleLook, _bounces;
    private nint _self;

    private readonly (double X, double Y, double PX, double PY)[] _legs = new (double, double, double, double)[4];
    private readonly double[] _nextKick = new double[4];
    private bool _legsSwinging;

    // The move the brain asked for (see Moves) and how far into it he is.
    private string _move = Moves.Idle, _variant = Variants.Normal;
    private double _moveStart, _nextBeat;
    private double _musicAt = double.MinValue, _musicPeriod = 0.5;
    private int _beat;
    private bool _moveDone;

    // Activities with props play in three phases: fetch the prop (intro), use it (loop), put it away (outro).
    private enum Phase { Intro, Loop, Outro }
    private Phase _phase = Phase.Loop;
    private double _phaseStart;
    private (string Move, string Variant)? _pending;
    private bool _flip, _popped;

    // A quick move (Claude Code's steps) skips the fetch-and-put-away: its prop just pops in and out.
    private bool _quick;

    public double X { get; private set; }
    public double Y { get; private set; }
    public double VX { get; private set; }
    public double VY { get; private set; }
    public int Scale { get; set; } = 3;
    public Activity Activity { get; private set; } = Activity.Airborne;
    public ClawdLook Look { get; private set; }
    public string Move => _move;

    /// <summary>Tilt in degrees (clockwise), around <see cref="Pivot"/> (screen px from his feet).</summary>
    public double Angle { get; private set; }
    public (double X, double Y) Pivot { get; private set; }

    /// <summary>Squash and stretch around his feet: 0 is normal, positive is tall and thin, negative wide and flat.</summary>
    public double Squash { get; private set; }

    public List<Particle> Particles { get; } = [];

    /// <summary>What he wears on his head (a prop name such as <c>hat.opus</c>), or nothing.</summary>
    public string? Hat { get; set; }

    /// <summary>How fast he works at Claude Code steps: below 1 slow and deliberate, above 1 snappy.</summary>
    public double Tempo { get; set; } = 1;

    public bool IsHeld => Activity == Activity.Held;

    /// <summary>Things that happen to his body (grabbed, thrown, poked, landed…), for the brain.</summary>
    public Action<PetEvent>? Emit { get; set; }

    public Clawd()
    {
        var palette = Art.Palette;
        _confetti = [palette['y'], palette['b'], palette['p'], palette['c'], palette['v'], palette['h']];
    }

    /// <summary>How smooth he needs to be right now: flying and held get the full refresh rate.</summary>
    public Pace Pace =>
        Activity is Activity.Held or Activity.Airborne ? Pace.Motion
        : Activity is Activity.Walk or Activity.Land || _phase != Phase.Loop || Math.Abs(Angle) > 0.3 || Math.Abs(Squash) > 0.01 ||
          !CalmMoves.Contains(_move) || Particles.Exists(p => p.Kind is not (ParticleKind.Z or ParticleKind.Thought)) ? Pace.Busy
        : Pace.Calm;

    public void Attach(nint self) => _self = self;

    /// <summary>A beat in the music that's playing: dancing and listening moves land on it.</summary>
    public void MusicBeat(double now, double bpm)
    {
        if (bpm is < 50 or > 200) return;
        _musicAt = now;
        _musicPeriod = 60 / bpm;
        if (_move is Moves.Dance or Moves.Headbang && _phase == Phase.Loop) _nextBeat = now;
    }

    private bool OnTheBeat(double now) => now - _musicAt < 2.5;

    /// <summary>Whether he's in his drawer (positions are then room pixels × scale).</summary>
    public bool InRoom => _world.Room is not null;

    /// <summary>Into his drawer: from now on the room is his world. He drops in at (x, y).</summary>
    public void EnterRoom(Rectangle room, IReadOnlyList<Platform> platforms, double x, double y)
    {
        _world.Room = room;
        _world.RoomPlatforms = platforms;
        PlaceInAir(x, y);
        _reportLanding = false;
    }

    /// <summary>The furniture changed: new things to stand on.</summary>
    public void SetRoomPlatforms(IReadOnlyList<Platform> platforms)
    {
        _world.RoomPlatforms = platforms;
        _nextScan = 0;
    }

    /// <summary>Out of his drawer, at screen point (x, y).</summary>
    public void LeaveRoom(double x, double y)
    {
        _world.Room = null;
        _world.RoomPlatforms = [];
        PlaceInAir(x, y);
    }

    /// <summary>Pops him over to (x, y) in a puff (to the furniture he wants to use).</summary>
    public void PopTo(double x, double y)
    {
        var u = (double)Scale;
        Puff(u, 5);
        PlaceInAir(x, y, clear: false);
        _reportLanding = false;
        Puff(u, 5);
    }

    private void PlaceInAir(double x, double y, bool clear = true)
    {
        X = x;
        Y = y;
        VX = VY = 0;
        Angle = _angleVelocity = 0;
        Pivot = (0, 0);
        if (clear) Particles.Clear();
        _support = null;
        _supportFrame = null;
        Activity = Activity.Airborne;
        _nextScan = 0;
        _bounces = 0;
    }

    /// <summary>The one screen he lives on (its device name), or null for all of them.</summary>
    public string? OnlyScreen
    {
        get => _world.OnlyScreen;
        set
        {
            if (_world.OnlyScreen == value) return;
            _world.OnlyScreen = value;
            _nextScan = 0;
            if (!InRoom && value is not null && !World.Allowed(value).Any(s => s.Bounds.Contains((int)X, (int)Y))) Spawn();
        }
    }

    /// <summary>Drop him in from above the bottom-right of his screen (the main one, unless he has one chosen).</summary>
    public void Spawn()
    {
        var screens = World.Allowed(_world.OnlyScreen);
        var area = (screens.Length == 1 ? screens[0] : Screen.PrimaryScreen!).WorkingArea;
        X = area.Right - area.Width * 0.15;
        Y = area.Top + area.Height * 0.25;
        VX = VY = 0;
        Angle = _angleVelocity = Squash = _squashVelocity = 0;
        Pivot = (0, 0);
        Particles.Clear();
        _support = null;
        Activity = Activity.Airborne;
        _nextScan = 0;
        _bounces = 0;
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
            default: UpdateGrounded(dt, now, u, cursor); break;
        }

        UpdateSprings(dt);
        UpdateLegs(dt, now, u);
        UpdateParticles(dt, now, u);
        Look = ChooseLook(now, cursor, u);
    }

    // ---- Moves (from the brain) -----------------------------------------------------------------

    /// <summary>
    /// Start a move (see <see cref="Moves"/>). In the air it starts once he's back on his feet. If he's busy with
    /// a prop, he puts it away first. A move that isn't <paramref name="staged"/> starts at once: no fetching or
    /// putting away, the props just pop.
    /// </summary>
    public void Perform(string move, string variant, double now, bool staged = true)
    {
        if (!staged || _quick)
        {
            if (Activity is Activity.Idle or Activity.Sit && move != _move && OutroLength(_move) > 0) PopProp(Scale);
            if (!staged)
            {
                Begin(move, variant, now, quick: true);
                return;
            }
            _quick = false;
            _move = Moves.Idle; // its prop is gone already
        }
        if (Activity is Activity.Idle or Activity.Sit && move != _move && OutroLength(_move) > 0)
        {
            _pending = (move, variant);
            if (_phase != Phase.Outro)
            {
                _phase = Phase.Outro;
                _phaseStart = now;
                _popped = false;
            }
            return;
        }
        Begin(move, variant, now);
    }

    private void Begin(string move, string variant, double now, bool quick = false)
    {
        var was = _move;
        _pending = null;
        _quick = quick;
        _phase = IntroLength(move) > 0 && !quick ? Phase.Intro : Phase.Loop;
        _phaseStart = now;
        _popped = false;
        _flip = ChooseFlip(move);
        _move = move;
        _variant = variant;
        _moveStart = _nextBeat = now;
        _beat = 0;
        _moveDone = false;
        _squashTarget = _moveAngle = 0;
        if (Activity is Activity.Held or Activity.Airborne or Activity.Land) return;
        if (quick && move != was && IntroLength(move) > 0) PopProp(Scale);
        StartMove(now);
    }

    private void StartMove(double now)
    {
        var u = (double)Scale;
        switch (_move)
        {
            case Moves.Walk or Moves.Explore:
                if (_moveDone || _support is not { } support || !PickWalkTarget(support, _move == Moves.Explore, u))
                {
                    Activity = Activity.Idle;
                    break;
                }
                Activity = Activity.Walk;
                _activityEnd = now + 20;
                break;

            case Moves.Sleep:
                Activity = Activity.Sleep;
                _nextZ = now + 0.5;
                break;

            case Moves.Hop:
                Activity = Activity.Idle;
                if (_moveDone) break;
                _moveDone = true;
                Hop(u, _variant == Variants.Sleepy ? 0.5 : 1);
                break;

            case Moves.Startle:
                Activity = Activity.Idle;
                if (_moveDone) break;
                _moveDone = true;
                if (_variant == Variants.Grumpy)
                {
                    Puff(u, 4); // a huff, and no hop
                    break;
                }
                if (_variant == Variants.Nervous) Sweat(u);
                _squintUntil = now + 0.35;
                Hop(u, PokeHopSpeed / HopSpeed);
                break;

            default:
                Activity = SittingMoves.Contains(_move) && _phase == Phase.Loop ? Activity.Sit : Activity.Idle;
                break;
        }
    }

    private static double IntroLength(string move) => move switch
    {
        Moves.Laptop => 1.15,
        Moves.Read or Moves.Coffee or Moves.Game => 0.75,
        Moves.Music => 0.6,
        Moves.Bubbles => 0.45,
        Moves.Juggle or Moves.Yoyo => 0.3,
        _ => 0,
    };

    private static double OutroLength(string move) => move switch
    {
        Moves.Laptop => 1.1,
        Moves.Read or Moves.Coffee or Moves.Game => 0.6,
        Moves.Music => 0.5,
        Moves.Bubbles => 0.35,
        Moves.Juggle or Moves.Yoyo => 0.25,
        _ => 0,
    };

    /// <summary>Which way he turns: toward the side with room for a prop on the ground, else either way.</summary>
    private bool ChooseFlip(string move)
    {
        if (!TurnedMoves.Contains(move)) return false;
        if (move == Moves.Laptop && _support is { } s)
        {
            var u = (double)Scale;
            double left = X - s.Left, right = s.Right - X;
            if (left < 24 * u || right < 24 * u) return right > left;
        }
        return _rng.Next(2) == 0;
    }

    /// <summary>Steps through intro → loop → outro, and sits him down or stands him up between them.</summary>
    private void UpdatePhase(double now, double u)
    {
        var t = now - _phaseStart;
        switch (_phase)
        {
            case Phase.Intro:
                if (!_popped && t >= PopTime(_move, intro: true))
                {
                    _popped = true;
                    PopProp(u);
                }
                if (t < IntroLength(_move)) return;
                _phase = Phase.Loop;
                _phaseStart = _moveStart = _nextBeat = now;
                _beat = 0;
                if (SittingMoves.Contains(_move)) Activity = Activity.Sit;
                break;

            case Phase.Outro:
                if (Activity == Activity.Sit) Activity = Activity.Idle; // stand up first
                if (!_popped && t >= PopTime(_move, intro: false))
                {
                    _popped = true;
                    PopProp(u);
                }
                if (t < OutroLength(_move)) return;
                var (move, variant) = _pending ?? (Moves.Idle, Variants.Normal);
                _move = Moves.Idle; // the old activity is over; don't play its outro again
                Begin(move, variant, now);
                break;
        }
    }

    /// <summary>When the prop appears in (or vanishes from) his hand, with a little puff.</summary>
    private static double PopTime(string move, bool intro) => (move, intro) switch
    {
        (Moves.Laptop, true) => 0.2,
        (Moves.Laptop, false) => 0.9,
        (Moves.Read or Moves.Coffee or Moves.Game, true) => 0.2,
        (Moves.Read or Moves.Coffee or Moves.Game, false) => 0.45,
        (Moves.Music, true) => 0.2,
        (Moves.Music, false) => 0.25,
        (Moves.Bubbles, true) => 0.2,
        (Moves.Bubbles, false) => 0.15,
        _ => double.MaxValue,
    };

    private void PopProp(double u)
    {
        var side = _flip ? 1 : -1;
        var (dx, dy) = _move switch
        {
            Moves.Laptop => (side * 13.0, 13.0),
            Moves.Music => (0.0, 16.0),
            Moves.Bubbles => (10.0, 16.0),
            _ => (side * 11.0, 9.0),
        };
        for (var i = 0; i < 4; i++)
            Particles.Add(new Particle
            {
                Kind = ParticleKind.Puff,
                X = X + dx * u + (_rng.NextDouble() * 2 - 1) * 2 * u, Y = Y - dy * u + (_rng.NextDouble() * 2 - 1) * 2 * u,
                VX = (_rng.NextDouble() * 2 - 1) * 10 * u, VY = (_rng.NextDouble() * 2 - 1) * 10 * u, Life = 0.35,
            });
    }

    private bool PickWalkTarget(Platform support, bool explore, double u)
    {
        var half = HalfWidth * u;
        if (explore && support.Window != 0)
        {
            _walkTarget = _rng.Next(2) == 0 ? support.Left - half : support.Right + half;
            return true;
        }
        var lo = support.Left + half;
        var hi = support.Right - half;
        if (hi <= lo) return false;
        var reach = Math.Min(hi - lo, 120 * u);
        _walkTarget = Math.Clamp(X + (_rng.NextDouble() * 2 - 1) * reach, lo, hi);
        return true;
    }

    /// <summary>Per-frame part of a move: beats, hops, particles, sway.</summary>
    private void AnimateMove(double now, double u)
    {
        UpdatePhase(now, u);
        if (_phase == Phase.Intro && now - _phaseStart < 0.2) _squashTarget = -0.06; // a little wind-up
        else if (_move != Moves.Stretch) _squashTarget = 0;
        if (_phase != Phase.Loop)
        {
            _moveAngle = 0;
            return;
        }
        var t = now - _moveStart;
        var beatNow = now >= _nextBeat;
        double Beat(double seconds)
        {
            _nextBeat = now + seconds;
            _beat++;
            return seconds;
        }

        switch (_move)
        {
            case Moves.Celebrate:
                if (!beatNow) break;
                switch (_variant)
                {
                    case Variants.Grumpy:
                        if (_beat == 0) { Hop(u, 0.35); Confetti(u, 3); }
                        Beat(99);
                        break;
                    case Variants.Sleepy:
                        if (_beat == 0) Confetti(u, 5);
                        Beat(99);
                        break;
                    default:
                        var happy = _variant == Variants.Happy;
                        Hop(u, happy ? 0.9 : 0.7);
                        Confetti(u, happy ? 14 : 10);
                        if (happy) Hearts(u, 2);
                        Beat(happy ? 0.55 : 0.65);
                        break;
                }
                break;

            case Moves.Dance:
                _moveAngle = (_beat % 2 == 0 ? 1 : -1) * (_variant == Variants.Grumpy ? 3 : 7);
                if (beatNow)
                {
                    _squashVelocity -= 1.5;
                    // With music, the next beat comes with the music (a bit late if a beat goes unheard).
                    Beat(OnTheBeat(now) ? _musicPeriod * 1.25
                        : _variant switch { Variants.Happy => 0.33, Variants.Sleepy => 0.6, _ => 0.4 });
                }
                break;

            case Moves.Headbang:
                _moveAngle = _beat % 2 == 0 ? 0 : 14;
                if (beatNow)
                {
                    if (_beat % 2 == 0) _squashVelocity -= 2;
                    Beat(OnTheBeat(now) ? _musicPeriod / 2 : 0.25);
                }
                break;

            case Moves.Nervous:
                var jitter = _variant == Variants.Nervous ? 3.5 : _variant == Variants.Grumpy ? 1 : 2.5;
                _moveAngle = Math.Sin(t * 40) * jitter;
                if (beatNow)
                {
                    Sweat(u);
                    Beat(_variant == Variants.Nervous ? 0.6 : _variant == Variants.Grumpy ? 99 : 0.9);
                }
                break;

            case Moves.Wave:
                if (beatNow)
                {
                    var calm = _variant is Variants.Grumpy or Variants.Sleepy;
                    if (!calm && _beat % 6 == 5) Hop(u, 0.35);
                    Beat(calm ? 0.6 : 0.25);
                }
                break;

            case Moves.Curious:
                if (_beat == 0 && beatNow)
                {
                    if (_variant == Variants.Normal) Spark(u);
                    Beat(99);
                }
                break;

            case Moves.Happy:
                if (_variant == Variants.Grumpy) break;
                if (beatNow)
                {
                    Hearts(u, 1);
                    _squashVelocity += 1.5;
                    Beat(0.6);
                }
                break;

            case Moves.Dizzy:
                _moveAngle = Math.Sin(t * 6) * 8 * Math.Exp(-t * 0.8);
                if (_beat == 0 && beatNow)
                {
                    Stars(u);
                    if (_variant == Variants.Grumpy) Puff(u, 3);
                    Beat(99);
                }
                break;

            case Moves.Stretch:
                _squashTarget = 0.14 * Math.Sin(Math.Min(t / 2.2, 1) * Math.PI);
                break;

            case Moves.Music:
                // Nodding along to the beat if there is one, swaying otherwise.
                _moveAngle = OnTheBeat(now)
                    ? Math.Sin(Math.Min(1, (now - _musicAt) / _musicPeriod) * Math.PI) * 4
                    : Math.Sin(t * Math.PI * 2 / 0.9) * 5;
                if (beatNow)
                {
                    Note(u);
                    Beat(1.1 + _rng.NextDouble() * 0.6);
                }
                break;

            case Moves.Coffee:
                if (beatNow)
                {
                    if (!Sipping(t)) Steam(u);
                    Beat(0.8);
                }
                break;

            case Moves.Game:
                if (beatNow)
                {
                    if (_rng.NextDouble() < 0.3) _squashVelocity += 2; // an exciting moment
                    Beat(1 + _rng.NextDouble() * 2);
                }
                break;

            case Moves.Bubbles:
                if (beatNow)
                {
                    Bubble(u);
                    Beat(0.35 + _rng.NextDouble() * 0.4);
                }
                break;

            // ---- The PC ----
            case Moves.Hot: // fanning himself, sweating, a little out of breath
                _moveAngle = Math.Sin(t * Math.PI * 2 / 1.6) * 2;
                if (beatNow)
                {
                    if (_beat % 3 == 0) Sweat(u);
                    _squashVelocity -= 0.6;
                    Beat(_variant == Variants.Nervous ? 0.3 : 0.45);
                }
                break;

            case Moves.Impatient: // tapping his foot; a huff now and then if he's grumpy
                if (beatNow)
                {
                    if (_variant == Variants.Grumpy && _beat % 12 == 11) Puff(u, 2);
                    Beat(_variant == Variants.Sleepy ? 0.5 : 0.3);
                }
                break;

            case Moves.Pose: // say cheese: a flash and a little bounce
                if (_beat == 0 && beatNow)
                {
                    Stars(u);
                    _squashVelocity += 2.5;
                    Beat(99);
                }
                break;

            // ---- Claude Code at work ----
            case Moves.Think:
                if (beatNow)
                {
                    if (_beat % 4 < 3) Thought(u, _beat % 4); // . .. ... (pause)
                    Beat(0.45 / Tempo);
                }
                break;

            case Moves.Hammer:
                if (beatNow)
                {
                    var down = _beat % 2 == 0; // the beat that's starting: down (tap) or back up
                    if (down)
                    {
                        _squashVelocity -= 1.2;
                        Dust(X + 12 * u, Y - 2 * u, 2, u);
                    }
                    Beat((down ? 0.2 : 0.3) / Tempo);
                }
                break;

            case Moves.Magnify:
                _moveAngle = Math.Sin(t * 1.6 * Tempo) * 4;
                break;

            case Moves.Binoculars:
                _moveAngle = Math.Sin(t * 0.9 * Tempo) * 6;
                break;

            case Moves.Squish:
                _squashTarget = -0.12 - 0.06 * Math.Sin(t * 3);
                if (beatNow)
                {
                    Puff(u, 2);
                    Beat(1.2);
                }
                break;
        }
    }

    private static bool Sipping(double t) => t % 4.5 > 3.3;

    // ---- Dragging -------------------------------------------------------------------------------

    public void Grab(double now, Point cursor)
    {
        _grabbedGrounded = Activity is not (Activity.Airborne or Activity.Held) && _support is not null;
        _grabSupport = _support;
        _grabFrame = _supportFrame;
        _grabSpot = (X, Y);

        Activity = Activity.Held;
        _support = null;
        _phase = Phase.Loop;
        _pending = null;
        VX = VY = 0;
        Pivot = (cursor.X - X, cursor.Y - Y);
        _grabCursor = (cursor.X, cursor.Y);
        _grabTime = now;
        _drag.Clear();
        _drag.Add(now, cursor.X, cursor.Y);
        Emit?.Invoke(PetEvent.Now("pet.grabbed"));
    }

    public void DragTo(double now, Point cursor) => _drag.Add(now, cursor.X, cursor.Y);

    public void Release(double now, Point cursor)
    {
        if (Activity != Activity.Held) return;
        var u = (double)Scale;
        _drag.Add(now, cursor.X, cursor.Y);
        var moved = Math.Abs(cursor.X - _grabCursor.X) + Math.Abs(cursor.Y - _grabCursor.Y);

        if (moved < 4 && now - _grabTime < 0.3)
        {
            // A click, not a drag: a poke. He stays where he was; the brain decides how he takes it.
            if (_grabbedGrounded)
            {
                (X, Y) = _grabSpot;
                _support = _grabSupport;
                _supportFrame = _grabFrame;
                Activity = Activity.Idle;
            }
            else
            {
                Activity = Activity.Airborne;
            }
            Pivot = (0, 0);
            Emit?.Invoke(PetEvent.Now("pet.poked"));
            return;
        }

        Activity = Activity.Airborne;
        _nextScan = 0; // windows may have moved while he was held
        _bounces = 0;
        _reportLanding = true;
        var (vx, vy) = _drag.Velocity(now);
        var speed = Math.Sqrt(vx * vx + vy * vy);
        var max = MaxThrow * u;
        if (speed > max) { vx *= max / speed; vy *= max / speed; }
        VX = vx;
        VY = vy;
        Emit?.Invoke(speed > ThrownAbove * u
            ? PetEvent.Now("pet.thrown", new Dictionary<string, string> { ["speed"] = $"{Math.Min(speed, max) / u:F0}" })
            : PetEvent.Now("pet.dropped"));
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
        if (nx < minX) { nx = minX; VX = Math.Abs(VX) * 0.5; _bounces++; }
        if (nx > maxX) { nx = maxX; VX = -Math.Abs(VX) * 0.5; _bounces++; }

        var top = _world.TopAt(nx, ny) + BodyHeight * u;
        if (ny < top && VY < 0) { ny = top; VY = -VY * 0.3; _bounces++; }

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
                    _bounces++;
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
        _supportFrame = p.Window > 0 ? World.Frame(p.Window) : null;
        var impact = Math.Clamp(VY / (BounceAbove * u), 0.3, 1);
        _squashVelocity = -6 * impact; // springs wide and flat, then back
        VX = VY = 0;
        Dust(X, Y, 5, u);
        if (_reportLanding)
        {
            _reportLanding = false;
            Emit?.Invoke(PetEvent.Now(_bounces >= 2 ? "pet.crashed" : "pet.landed"));
        }
        _bounces = 0;
    }

    private void Fall()
    {
        Activity = Activity.Airborne;
        _support = null;
        _supportFrame = null;
        VY = Math.Max(VY, 0);
        _nextScan = 0;
        _bounces = 0;
        _reportLanding = true;
        if (_move is Moves.Walk or Moves.Explore) _moveDone = true; // walked off the edge: that was the walk
        Emit?.Invoke(PetEvent.Now("pet.fell"));
    }

    // ---- On the ground --------------------------------------------------------------------------

    private void UpdateGrounded(double dt, double now, double u, Point cursor)
    {
        if (_support is not { } support) { Fall(); return; }

        // Ride the window he stands on; fall when it goes away (furniture in his drawer has negative ids).
        if (support.Window > 0)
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

        switch (Activity)
        {
            case Activity.Land:
                if (now >= _activityEnd) StartMove(now); // carry on with whatever he was doing
                break;

            case Activity.Idle:
            case Activity.Sit:
                AnimateMove(now, u);
                break;

            case Activity.Walk:
                var step = WalkSpeed * u * dt;
                var dir = Math.Sign(_walkTarget - X);
                var bounds = _world.VirtualBounds;
                X = Math.Clamp(X + dir * Math.Min(step, Math.Abs(_walkTarget - X)),
                    bounds.Left + HalfWidth * u, bounds.Right - HalfWidth * u);
                if (Math.Abs(_walkTarget - X) < 0.5 || now >= _activityEnd)
                {
                    _moveDone = true;
                    Activity = Activity.Idle;
                }
                break;
        }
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
        var grounded = Activity is Activity.Idle or Activity.Sit;
        double target = Activity switch
        {
            Activity.Held => Math.Clamp(_drag.Velocity(LastNow).X * 0.02, -35, 35),
            Activity.Airborne => Math.Clamp(VX / Scale * 0.04, -15, 15),
            _ when grounded => _moveAngle,
            _ => 0,
        };
        // Under-damped: he swings past and wobbles a little before settling.
        _angleVelocity += ((target - Angle) * 160 - _angleVelocity * 12) * dt;
        Angle += _angleVelocity * dt;
        if (Activity is not (Activity.Held or Activity.Airborne) && target == 0 && Math.Abs(Angle) < 0.3 && Math.Abs(_angleVelocity) < 2)
        {
            Angle = _angleVelocity = 0;
            Pivot = (0, 0);
        }

        var squashTarget = grounded ? _squashTarget : 0;
        _squashVelocity += ((squashTarget - Squash) * 220 - _squashVelocity * 14) * dt;
        Squash += _squashVelocity * dt;
        if (squashTarget == 0 && Math.Abs(Squash) < 0.01 && Math.Abs(_squashVelocity) < 0.05) Squash = _squashVelocity = 0;
    }

    private double LastNow { get; set; }

    // ---- Swinging legs ----------------------------------------------------------------------------

    /// <summary>
    /// Verlet pendulums: the hips move with his body (position, tilt), the tips follow on a rod of
    /// <see cref="LegLength"/>, so they trail behind when you swing him and hang down when he tilts.
    /// </summary>
    private void UpdateLegs(double dt, double now, double u)
    {
        if (Activity is not (Activity.Held or Activity.Airborne))
        {
            _legsSwinging = false;
            return;
        }

        var damp = Math.Exp(-LegDamping * dt);
        for (var i = 0; i < 4; i++)
        {
            var (hx, hy) = HipWorld(i, u);
            var (x, y, px, py) = _legs[i];
            if (!_legsSwinging)
            {
                x = px = hx;
                y = py = hy + LegLength * u;
                _nextKick[i] = now + 0.3 + i * 0.13;
            }
            else
            {
                var vx = (x - px) * damp;
                var vy = (y - py) * damp;
                px = x;
                py = y;
                x += vx;
                y += vy + LegGravity * u * dt * dt;

                // Now and then a little kick, held legs never quite rest.
                if (Activity == Activity.Held && now >= _nextKick[i])
                {
                    px -= (_rng.NextDouble() * 2 - 1) * 0.9 * u;
                    _nextKick[i] = now + 0.4 + _rng.NextDouble() * 0.9;
                }
            }

            // Keep the rod length.
            var dx = x - hx;
            var dy = y - hy;
            var len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-6) { dx = 0; dy = 1; len = 1; }
            x = hx + dx / len * LegLength * u;
            y = hy + dy / len * LegLength * u;
            _legs[i] = (x, y, px, py);
        }
        _legsSwinging = true;
    }

    /// <summary>A hip's screen position, through the same tilt the renderer applies.</summary>
    private (double X, double Y) HipWorld(int leg, double u)
    {
        var (fx, _) = ClawdArt.Feet(LegPose.Stand);
        var lx = (ClawdArt.HipColumns[leg] + ClawdArt.PadX + 0.5 - fx) * u;
        var ly = (ClawdArt.HipRow - 16) * u;
        var (r1, r2) = Rotate(lx - Pivot.X, ly - Pivot.Y, Angle);
        return (X + Pivot.X + r1, Y + Pivot.Y + r2);
    }

    private static (double X, double Y) Rotate(double x, double y, double degrees)
    {
        var a = degrees * Math.PI / 180;
        var (sin, cos) = Math.SinCos(a);
        return (x * cos - y * sin, x * sin + y * cos);
    }

    /// <summary>The leg tips in his own (tilted) frame, for drawing.</summary>
    private LegTips SwingingTips(double u)
    {
        LegTip Tip(int i)
        {
            var (hx, hy) = HipWorld(i, u);
            var (x, y) = Rotate(_legs[i].X - hx, _legs[i].Y - hy, -Angle);
            return new LegTip((sbyte)Math.Clamp(Math.Round(x / u * 3), -12, 12), (sbyte)Math.Clamp(Math.Round(y / u * 3), -12, 12));
        }
        return new LegTips(Tip(0), Tip(1), Tip(2), Tip(3));
    }

    /// <summary>Top of his head, in screen px (lower when he sits).</summary>
    private double HeadY(double u) => Y - (Activity == Activity.Sit ? 11 : 13) * u;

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
            switch (p.Kind)
            {
                case ParticleKind.Dust:
                    p.VY += 60 * u * dt;
                    break;
                case ParticleKind.Confetti:
                    p.VY = Math.Min(p.VY + 120 * u * dt, 18 * u);
                    p.VX *= 1 - 1.5 * dt;
                    p.X += Math.Sin(p.Age * 9 + p.Phase) * 6 * u * dt; // flutter
                    break;
                case ParticleKind.Sweat:
                    p.VY += 50 * u * dt;
                    break;
                case ParticleKind.Z or ParticleKind.Note or ParticleKind.Bubble or ParticleKind.Heart:
                    p.X += Math.Sin(p.Age * 3 + p.Phase) * 2 * u * dt;
                    break;
                case ParticleKind.Star:
                    // Circling his head; the centre follows him.
                    var a = p.Phase + p.Age * 5;
                    p.X = X + Math.Cos(a) * 9 * u;
                    p.Y = HeadY(u) - 2 * u + Math.Sin(a) * 2.5 * u;
                    continue;
            }
            p.X += p.VX * dt;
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

    private void Confetti(double u, int count)
    {
        for (var i = 0; i < count; i++)
            Particles.Add(new Particle
            {
                Kind = ParticleKind.Confetti,
                X = X + (_rng.NextDouble() * 2 - 1) * 4 * u, Y = HeadY(u),
                VX = (_rng.NextDouble() * 2 - 1) * 45 * u, VY = -(40 + _rng.NextDouble() * 40) * u,
                Life = 1.2 + _rng.NextDouble() * 0.6, Phase = _rng.NextDouble() * 6,
                Colour = _confetti[_rng.Next(_confetti.Length)],
            });
    }

    private void Hearts(double u, int count)
    {
        for (var i = 0; i < count; i++)
            Particles.Add(new Particle
            {
                Kind = ParticleKind.Heart,
                X = X + (_rng.NextDouble() * 2 - 1) * 8 * u, Y = HeadY(u) - 2 * u,
                VY = -10 * u, Life = 1.4, Phase = _rng.NextDouble() * 6,
            });
    }

    private void Sweat(double u)
    {
        var side = _rng.Next(2) == 0 ? -1 : 1;
        Particles.Add(new Particle
        {
            Kind = ParticleKind.Sweat,
            X = X + side * 8 * u, Y = HeadY(u) + 2 * u,
            VX = side * 6 * u, VY = -8 * u, Life = 0.8,
        });
    }

    private void Spark(double u) => Particles.Add(new Particle
    {
        Kind = ParticleKind.Spark, X = X + 7 * u, Y = HeadY(u) - 7 * u, VY = -3 * u, Life = 0.9,
    });

    private void Stars(double u)
    {
        for (var i = 0; i < 3; i++)
            Particles.Add(new Particle { Kind = ParticleKind.Star, Life = 2, Phase = i * Math.PI * 2 / 3 });
    }

    private void Puff(double u, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var side = i % 2 == 0 ? -1 : 1;
            Particles.Add(new Particle
            {
                Kind = ParticleKind.Puff,
                X = X + side * (3 + _rng.NextDouble() * 3) * u, Y = HeadY(u),
                VX = side * (6 + _rng.NextDouble() * 6) * u, VY = -(12 + _rng.NextDouble() * 6) * u,
                Life = 0.6,
            });
        }
    }

    private void Steam(double u) => Particles.Add(new Particle
    {
        Kind = ParticleKind.Puff, X = X + (_flip ? 11 : -11) * u, Y = Y - 9 * u,
        VX = (_rng.NextDouble() - 0.5) * 3 * u, VY = -7 * u, Life = 1,
    });

    private void Note(double u) => Particles.Add(new Particle
    {
        Kind = ParticleKind.Note, X = X + (_rng.Next(2) == 0 ? -1 : 1) * 10 * u, Y = HeadY(u),
        VX = (_rng.NextDouble() - 0.5) * 6 * u, VY = -9 * u, Life = 1.8, Phase = _rng.NextDouble() * 6,
    });

    private void Bubble(double u) => Particles.Add(new Particle
    {
        Kind = ParticleKind.Bubble, X = X + 9.5 * u, Y = Y - 17 * u,
        VX = (4 + _rng.NextDouble() * 10) * u, VY = -(4 + _rng.NextDouble() * 8) * u,
        Life = 1.2 + _rng.NextDouble() * 1.4, Phase = _rng.NextDouble() * 6,
    });

    /// <summary>One dot of a "..." above his head while he thinks.</summary>
    private void Thought(double u, int i) => Particles.Add(new Particle
    {
        Kind = ParticleKind.Thought, X = X + (9 + 3 * i) * u, Y = Y - (16 + 2 * i) * u, Life = 1.8 - 0.45 * i,
    });

    private ClawdLook ChooseLook(double now, Point cursor, double u)
    {
        if (now >= _nextBlink)
        {
            _blinkUntil = now + 0.12;
            _nextBlink = now + 2 + _rng.NextDouble() * 4;
        }
        var blinking = now < _blinkUntil;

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
            _ when blinking => EyeStyle.Blink,
            _ => EyeStyle.Open,
        };

        // Eyes: where he's walking, else at the cursor when it's near, else a lazy look around.
        int lookX, lookY = 0;
        var ex = cursor.X - X;
        var ey = cursor.Y - (Y - 10 * u);
        var cursorX = ex < -12 * u ? -1 : ex > 12 * u ? 1 : 0;
        var cursorY = ey < -8 * u ? -1 : 0;
        if (Activity == Activity.Walk) lookX = Math.Sign(_walkTarget - X);
        else if (ex * ex + ey * ey < 160 * 160 * u * u)
        {
            lookX = cursorX;
            lookY = cursorY;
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

        var look = new ClawdLook(arms, legs, eyes, lookX, lookY, Hat: Hat);
        if (_legsSwinging) look = look with { Tips = SwingingTips(u) };
        if (Activity is Activity.Idle or Activity.Sit) look = MovePose(look, now, blinking, cursorX, cursorY);
        return look;
    }

    /// <summary>How a move looks on top of his standing or sitting pose.</summary>
    private ClawdLook MovePose(ClawdLook look, double now, bool blinking, int cursorX, int cursorY)
    {
        var t = now - _moveStart;
        var grumpy = _variant == Variants.Grumpy;
        var sleepy = _variant == Variants.Sleepy;
        var even = _beat % 2 == 0;
        var squinting = now < _squintUntil;
        var atCursor = look with { LookX = cursorX, LookY = cursorY };

        switch (_move)
        {
            case Moves.Look:
                return atCursor;

            case Moves.Startle:
                if (squinting) return look;
                return grumpy
                    ? look with { Arms = ArmPose.Down, Eyes = EyeStyle.Blink, LookX = cursorX == 0 ? 1 : -cursorX }
                    : look with { Eyes = t < 1 ? EyeStyle.Wide : look.Eyes, LookX = cursorX, LookY = cursorY };

            case Moves.Dizzy:
                return look with { Eyes = EyeStyle.Dizzy };

            case Moves.Celebrate:
                return grumpy ? look with { Eyes = EyeStyle.Blink }
                    : look with { Arms = ArmPose.Up, Eyes = sleepy ? EyeStyle.Blink : EyeStyle.Happy };

            case Moves.Dance:
                return look with
                {
                    Arms = grumpy ? ArmPose.Out : even ? ArmPose.Up : ArmPose.Out,
                    Legs = even ? LegPose.Walk1 : LegPose.Walk2,
                    Eyes = grumpy || sleepy ? EyeStyle.Blink : EyeStyle.Happy,
                };

            case Moves.Headbang:
                return look with { Arms = ArmPose.Up, Eyes = even ? EyeStyle.Closed : EyeStyle.Open, LookY = 0 };

            case Moves.Nervous:
                return look with
                {
                    Arms = grumpy ? ArmPose.Down : ArmPose.Up,
                    Eyes = grumpy ? EyeStyle.Blink : EyeStyle.Wide,
                    LookX = (int)(now * 7) % 3 - 1,
                };

            case Moves.Wave:
                return atCursor with
                {
                    RightArm = even ? ArmPose.Up : ArmPose.Out,
                    Eyes = grumpy || sleepy ? EyeStyle.Blink : blinking ? EyeStyle.Blink : EyeStyle.Happy,
                };

            case Moves.Curious:
                return atCursor with
                {
                    Eyes = grumpy || sleepy ? EyeStyle.Blink : t < 0.6 ? EyeStyle.Wide : look.Eyes,
                };

            case Moves.Shy:
                return look with { Arms = ArmPose.Up, Legs = LegPose.Tuck, Eyes = EyeStyle.Closed };

            case Moves.Happy:
                return grumpy ? atCursor with { Eyes = EyeStyle.Blink }
                    : atCursor with { Eyes = EyeStyle.Happy, Arms = even ? ArmPose.Out : ArmPose.Up };

            case Moves.Stretch:
                return look with { Arms = ArmPose.Up, Eyes = EyeStyle.Closed, LookX = 0, LookY = 0 };

            case Moves.Juggle:
            {
                if (_phase != Phase.Loop) return look with { Arms = ArmPose.Up, LookX = 0, LookY = -1 };
                var frame = (int)(t * 30) % ClawdArt.JuggleFrames;
                var leftUp = frame % (ClawdArt.JuggleFrames / 3) < 6;
                return look with
                {
                    Toy = Toy.Juggle, Anim = frame,
                    Arms = leftUp ? ArmPose.Up : ArmPose.Out, RightArm = leftUp ? ArmPose.Out : ArmPose.Up,
                    LookX = 0, LookY = -1, Eyes = blinking ? EyeStyle.Blink : EyeStyle.Open,
                };
            }

            case Moves.Yoyo:
                if (_phase != Phase.Loop) return look with { LookX = 1, LookY = 1 };
                return look with
                {
                    Toy = Toy.Yoyo, Anim = (int)(t * 14) % ClawdArt.YoyoFrames,
                    LookX = 1, LookY = 1, Eyes = blinking ? EyeStyle.Blink : EyeStyle.Open,
                };

            case Moves.Laptop or Moves.Read or Moves.Coffee or Moves.Game:
                return TurnedPose(look, now, blinking) with { Flip = _flip };

            case Moves.Music:
            {
                var pt = now - _phaseStart;
                if (_phase == Phase.Intro)
                    return pt < 0.2 ? look with { LookY = -1 }
                        : look with { Arms = ArmPose.Up, Prop = "headphones", PropDY = pt < 0.45 ? -3 : 0, LookY = -1 };
                if (_phase == Phase.Outro)
                    return pt < 0.25 ? look with { Arms = ArmPose.Up, Prop = "headphones", PropDY = -3, LookY = -1 } : look;
                return look with { Prop = "headphones", Eyes = EyeStyle.Happy };
            }

            case Moves.Hot:
                return look with
                {
                    RightArm = even ? ArmPose.Up : ArmPose.Out, Eyes = grumpy || blinking ? EyeStyle.Blink : EyeStyle.Open, LookY = 1,
                };

            case Moves.Impatient:
                return atCursor with
                {
                    Arms = ArmPose.Down, Legs = even ? LegPose.Stand : LegPose.Walk1,
                    Eyes = blinking || sleepy || grumpy ? EyeStyle.Blink : EyeStyle.Open,
                };

            case Moves.Pose:
                return look with
                {
                    Arms = ArmPose.Up, RightArm = t < 1 ? ArmPose.Up : ArmPose.Out, Eyes = EyeStyle.Happy, LookX = 0, LookY = 0,
                };

            case Moves.Think:
                return look with
                {
                    LookX = (int)(t * Tempo / 1.6) % 3 - 1, LookY = -1,
                    RightArm = (int)(t / 3.5) % 2 == 1 ? ArmPose.Up : null, // scratches his head now and then
                    Eyes = blinking ? EyeStyle.Blink : EyeStyle.Open,
                };

            case Moves.Hammer:
                return look with
                {
                    // _beat is odd while the hammer is down (see AnimateMove).
                    RightArm = even ? ArmPose.Up : ArmPose.Out, Prop = even ? "hammer.up" : "hammer.down", Extra = "plank",
                    LookX = 1, LookY = 1, Eyes = even ? look.Eyes : EyeStyle.Closed,
                };

            case Moves.Magnify:
                return look with
                {
                    RightArm = ArmPose.Out, Prop = "magnifier", PropDY = (int)(t * Tempo / 0.8) % 2,
                    LookX = 1, LookY = 0, Eyes = EyeStyle.Wide,
                };

            case Moves.Binoculars:
                return look with { Arms = ArmPose.Out, Prop = "binoculars" };

            case Moves.Squish:
                return look with { Arms = ArmPose.Down, Eyes = EyeStyle.Closed, LookX = 0, LookY = 0 };

            case Moves.Bubbles:
            {
                var pt = now - _phaseStart;
                if (_phase == Phase.Intro && pt < 0.2) return look with { LookX = 1 };
                if (_phase == Phase.Outro && pt >= 0.15) return look with { LookX = 1 };
                return look with { Prop = "wand", RightArm = ArmPose.Up, LookX = 1, LookY = -1 };
            }

            default:
                return look;
        }
    }

    /// <summary>
    /// The turned activities, all drawn facing left (the frame is mirrored to face right):
    /// fetch the prop (front view, held up), turn three-quarters, sit and use it; then the same in reverse.
    /// </summary>
    private ClawdLook TurnedPose(ClawdLook look, double now, bool blinking)
    {
        var pt = now - _phaseStart;
        var front = look with { Turned = false, LookX = -1, LookY = 0, RightArm = null };
        var turnedStand = look with { Turned = true, Legs = LegPose.TurnStand, LookX = -1, LookY = 0, RightArm = null };
        var turnedSit = turnedStand with { Legs = LegPose.TurnSit };

        if (_move == Moves.Laptop)
        {
            ClawdLook Fetch(int step) => step switch
            {
                0 => front with { Arms = ArmPose.Out, Eyes = EyeStyle.Blink },
                1 => front with { Arms = ArmPose.Up, RightArm = ArmPose.Out, Prop = "laptop.folded", LookY = -1 },
                2 => front with { Arms = ArmPose.Up, RightArm = ArmPose.Out, Prop = "laptop.half", LookY = -1 },
                3 => front with { Arms = ArmPose.Out, Prop = "laptop.open", PropDY = 2 },
                _ => turnedStand with { Arms = ArmPose.Reach, Prop = "laptop.open", PropDY = 2 },
            };
            if (_phase == Phase.Intro) return Fetch(pt < 0.2 ? 0 : pt < 0.45 ? 1 : pt < 0.7 ? 2 : pt < 0.95 ? 3 : 4);
            if (_phase == Phase.Outro)
                return pt < 0.2 ? Fetch(4) : pt < 0.45 ? Fetch(3) : pt < 0.7 ? Fetch(2) : pt < 0.9 ? Fetch(1) : front with { Arms = ArmPose.Out };

            // Typing in bursts, with a pause now and then to think.
            var t = (now - _moveStart) * (_quick ? Tempo : 1);
            var typing = t % 7 < 5.5;
            var screen = (int)(t / 0.4) % 2 == 0 ? "laptop.open" : "laptop.open2";
            return turnedSit with
            {
                Prop = screen,
                Arms = !typing ? ArmPose.Reach : (int)(t / 0.15) % 2 == 0 ? ArmPose.Type1 : ArmPose.Type2,
                LookY = typing ? 0 : -1,
                Eyes = blinking ? EyeStyle.Blink : EyeStyle.Open,
            };
        }

        // Book, mug or game: held in his hand the whole time.
        var (prop, holding) = _move switch
        {
            Moves.Read => ("book.side", ArmPose.Lift),
            Moves.Coffee => ("mug.side", ArmPose.Reach),
            _ => ("game.side", ArmPose.Type1),
        };
        if (_phase == Phase.Intro)
            return pt < 0.2 ? front with { Eyes = EyeStyle.Blink }
                : pt < 0.45 ? front with { Arms = _move == Moves.Read ? ArmPose.Up : ArmPose.Out, RightArm = ArmPose.Out, Prop = prop }
                : turnedStand with { Arms = holding, Prop = prop };
        if (_phase == Phase.Outro)
            return pt < 0.25 ? turnedStand with { Arms = holding, Prop = prop }
                : pt < 0.45 ? front with { Arms = _move == Moves.Read ? ArmPose.Up : ArmPose.Out, RightArm = ArmPose.Out, Prop = prop }
                : front;

        var lt = now - _moveStart;
        var eyes = blinking ? EyeStyle.Blink : EyeStyle.Open;
        switch (_move)
        {
            case Moves.Read when _quick: // reading Claude's files: glasses on, pages flying
                return turnedSit with
                {
                    Arms = ArmPose.Lift, Prop = (int)(lt * Tempo / 0.7) % 2 == 0 ? "book.side" : "book.side2",
                    Extra = "glasses.turn", Eyes = eyes,
                };
            case Moves.Read:
                return turnedSit with
                {
                    Arms = ArmPose.Lift, Prop = lt % 6 > 5.5 ? "book.side2" : "book.side",
                    LookY = (int)(lt / 1.2) % 2, Eyes = eyes,
                };
            case Moves.Coffee:
                return Sipping(lt)
                    ? turnedSit with { Arms = ArmPose.Lift, Prop = "mug.side.sip", Eyes = EyeStyle.Closed }
                    : turnedSit with { Arms = ArmPose.Reach, Prop = "mug.side", Eyes = eyes };
            default:
                return turnedSit with
                {
                    Arms = (int)(lt / 0.25) % 3 == 0 ? ArmPose.Type2 : ArmPose.Type1,
                    Prop = (int)(lt / 0.3) % 2 == 0 ? "game.side" : "game.side2",
                    LookY = 1, Eyes = Math.Abs(Squash) > 0.05 ? EyeStyle.Wide : eyes,
                };
        }
    }
}
