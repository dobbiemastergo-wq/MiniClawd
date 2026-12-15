using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using MiniClawd.Brain;

namespace MiniClawd.Body;

/// <summary>
/// The window Mini Clawd lives in: a small, always-on-top, layered window drawn with per-pixel alpha
/// (<c>UpdateLayeredWindow</c>). Windows sends clicks only to his visible pixels, so everything around
/// him stays click-through. The window follows him around the screen every frame.
/// </summary>
public sealed class PetWindow : Form
{
    // Room around his frame (which already has room for props), in sprite pixels: tilting, squashing, particles.
    private const int MarginX = 2, MarginTop = 4, MarginBottom = 3;

    private const double SleepAfterSeconds = 120;

    private readonly ClawdArt _art = ClawdArt.Load();
    private readonly Clawd _clawd = new();
    private readonly FrameClock _clock;
    private int _refreshRate = 60;
    private readonly Stopwatch _time = Stopwatch.StartNew();
    private readonly ClawdPainter _painter;

    private readonly LayeredSurface _surface = new();
    private double _last, _nextChecks;
    private bool _hiddenForFullScreen, _paused;
    private string _lastKey = "";

    private readonly PetBrain _brain;
    private readonly ConcurrentQueue<PetEvent> _events = new();
    private readonly IDisposable _subscription;
    private readonly EventBus _bus;
    private int _performing = -1;
    private bool _userIdle;

    /// <summary>Sprite pixels are drawn this many screen pixels wide at 100% display scaling.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SizeLevel { get; set; } = 3;

    /// <summary>How see-through he is: 255 solid.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public byte Opacity
    {
        get => _opacity;
        set
        {
            _opacity = value;
            _lastKey = "";
        }
    }

    private byte _opacity = 255;

    /// <summary>The one screen he lives on (its device name), or null for all of them.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? OnlyScreen
    {
        get => _clawd.OnlyScreen;
        set => _clawd.OnlyScreen = value;
    }

    /// <summary>Show Claude Code's other sessions as buddies, subagents as clones, and the model's hat.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowBuddies { get; set; } = true;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowClones { get; set; } = true;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowHats { get; set; } = true;

    /// <summary>His drawer at the right screen edge. Switching it off takes him out of it.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool DrawerEnabled
    {
        get => _drawerEnabled;
        set
        {
            _drawerEnabled = value;
            if (value) return;
            if (_stored) TakeOut();
            _drawer.Hide();
        }
    }

    private bool _drawerEnabled = true;

    /// <summary>What Claude Code is up to (his hat, buddies and clones); read a few times a second.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<ClaudePresence>? Presence { get; set; }

    private readonly DrawerWindow _drawer;
    private bool _stored, _drawerWasVisible;
    private double _nextDrawerCheck;

    /// <summary>He's in his drawer (or just went in or came out): the app updates its menu.</summary>
    public event Action<bool>? StoredChanged;

    /// <summary>Whether he's in his drawer.</summary>
    public bool Stored => _stored;

    private readonly List<MiniWindow> _minis = [];
    private double _nextPresence, _groundY = double.NaN, _lastPetX = double.NaN;
    private int _behind = -1;

    /// <summary>Right-click on him: the app shows its menu at this screen point.</summary>
    public event EventHandler<Point>? MenuRequested;

    /// <param name="brain">Decides what he does; only touched on this window's thread.</param>
    /// <param name="bus">Where events come from (any thread) and where his body's own events go.</param>
    public PetWindow(PetBrain brain, EventBus bus)
    {
        _brain = brain;
        _bus = bus;
        _subscription = bus.Subscribe(_events.Enqueue);
        _clawd.Emit = bus.Publish;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(1, 1);
        Cursor = Cursors.Hand;
        Text = "Mini Clawd";

        _painter = new ClawdPainter(_art);
        _drawer = new DrawerWindow(_art);
        _drawer.TakeOutRequested += point => TakeOut(point, carried: true);
        _drawer.ComeOutRequested += () => TakeOut(null, carried: false);
        _drawer.CarryMoved += point => _clawd.DragTo(Now, point);
        _drawer.CarryReleased += point => ReleaseAt(point);
        _drawer.Decorated += () => { if (_stored) _clawd.SetRoomPlatforms(_drawer.RoomPlatforms()); };
        _drawer.Inside = () => _stored ? (_clawd.X, _clawd.Y) : null;

        _clock = new FrameClock(this, Tick);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST | Native.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case Native.WM_MOUSEACTIVATE:
                m.Result = Native.MA_NOACTIVATE; // grabbing him never steals focus from your app
                return;
            case Native.WM_DPICHANGED:
                return; // he sizes himself per monitor every frame
        }
        base.WndProc(ref m);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _clawd.Attach(Handle);
        _clawd.Spawn();
        _last = Now;
        _clock.Fps = 30;
        _drawer.Scale = DrawerScale();
        if (_drawer.Home.Inside) BeginInvoke(() => PutAway(landing: false)); // he was in his drawer last time
    }

    // ---- His drawer -----------------------------------------------------------------------------

    private int DrawerScale()
    {
        var corner = Screen.AllScreens.OrderByDescending(s => s.Bounds.Right).First().WorkingArea;
        var dpi = Native.DpiAt(corner.Right - 1, corner.Bottom - 1);
        return Math.Max(1, (int)Math.Round(SizeLevel * dpi / 96.0, MidpointRounding.AwayFromZero));
    }

    /// <summary>Into his drawer: he drops in from the top, at <paramref name="screen"/> if given.</summary>
    public void PutAway(Point? screen = null, bool landing = true)
    {
        if (_stored || !_drawerEnabled) return;
        if (_clawd.IsHeld) _clawd.Release(Now, Cursor.Position);
        _drawer.Scale = DrawerScale();
        _clawd.Scale = _drawer.Scale;
        var room = _drawer.RoomBounds;
        var at = screen is { } p ? _drawer.ToRoom(p) : new Point(room.Width / 2, room.Height / 3);
        var x = Math.Clamp(at.X, 12 * _clawd.Scale, room.Width - 12 * _clawd.Scale);
        _clawd.EnterRoom(room, _drawer.RoomPlatforms(), x, Math.Clamp(at.Y, 16 * _clawd.Scale, room.Height / 2));
        _stored = true;
        _drawer.SetInside(true);
        base.Hide();
        foreach (var mini in _minis) mini.Hide();
        if (landing) _drawer.ShowLanding(Now);
        _bus.Publish(PetEvent.Now("pet.stored"));
        StoredChanged?.Invoke(true);
    }

    /// <summary>
    /// Out of his drawer: held under the cursor (<paramref name="carried"/>, dragged out of the room), or dropped
    /// next to the drawer.
    /// </summary>
    public void TakeOut(Point? cursor = null, bool carried = false)
    {
        if (!_stored) return;
        var origin = _drawer.RoomOrigin;
        var s = _clawd.Scale;
        double x, y;
        if (carried && cursor is { } c)
        {
            x = origin.X + _clawd.X;
            y = origin.Y + _clawd.Y;
        }
        else
        {
            x = origin.X - 24 * s;
            y = origin.Y + 10 * s;
        }
        _stored = false;
        _drawer.SetInside(false);
        _clawd.LeaveRoom(x, y);
        if (carried && cursor is { } held)
        {
            _clawd.Grab(Now, held);
            _clock.Fps = Math.Min(_refreshRate, 144);
        }
        _lastKey = "";
        if (!_paused && !_hiddenForFullScreen) base.Show();
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        _bus.Publish(PetEvent.Now("pet.out"));
        StoredChanged?.Invoke(false);
    }

    /// <summary>Let go of him: into the drawer if he's over it, otherwise a normal drop or throw.</summary>
    private void ReleaseAt(Point cursor)
    {
        if (_clawd.IsHeld && _drawerEnabled && _drawer.Accepts(cursor))
        {
            PutAway(cursor);
            return;
        }
        _clawd.Release(Now, cursor);
    }

    /// <summary>Drawer bookkeeping each frame: slide it, draw it, and run his life inside while he's stored.</summary>
    private bool StepDrawer(double now, double dt)
    {
        var cursor = Cursor.Position;
        if (now >= _nextDrawerCheck)
        {
            _nextDrawerCheck = now + 2;
            var scale = DrawerScale();
            if (scale != _drawer.Scale)
            {
                _drawer.Scale = scale;
                if (_stored)
                {
                    PutBackAfterRescale();
                }
            }
        }
        _drawer.Step(now, dt, cursor, !_stored && _clawd.IsHeld && _drawer.NearEdge(cursor));
        if (_stored && _drawer.ShowingRoom)
        {
            _clawd.Scale = _drawer.Scale;
            _clawd.Update(dt, now, _drawer.ToRoom(cursor));
        }
        _drawer.Render(_stored ? _clawd : null, now);

        // The drawer just slid out: keep him above it while he's carried over it.
        if (_drawer.Visible && !_drawerWasVisible && Visible)
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        _drawerWasVisible = _drawer.Visible;
        return _drawer.Busy;
    }

    /// <summary>The screen's scaling changed while he's inside: put him back on the floor at the new size.</summary>
    private void PutBackAfterRescale()
    {
        _stored = false;
        _clawd.LeaveRoom(0, 0);
        PutAway(landing: false);
    }

    /// <summary>In his drawer he goes to his furniture: the bed to sleep, the bookshelf to read, and so on.</summary>
    private void UseFurniture(string move)
    {
        if (!_stored || _clawd.IsHeld || _drawer.SpotFor(move) is not { } spot) return;
        if (Math.Abs(spot.X - _clawd.X) < 6 * _clawd.Scale && Math.Abs(spot.Y - _clawd.Y) < 2) return;
        _clawd.PopTo(spot.X, spot.Y - 2 * _clawd.Scale);
    }

    /// <summary>Drop him back onto the main screen (e.g. if he got lost).</summary>
    public void Respawn()
    {
        if (_stored)
        {
            TakeOut();
            return;
        }
        _clawd.Spawn();
        _lastKey = "";
    }

    /// <summary>Hide him and stop all work (0 fps), or bring him back.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Paused
    {
        get => _paused;
        set
        {
            _paused = value;
            if (value) { base.Hide(); _drawer.Hide(); _clock.Fps = 1; }
            else if (!_hiddenForFullScreen && !_stored) { base.Show(); _lastKey = ""; }
        }
    }

    private double Now => _time.Elapsed.TotalSeconds;

    private void Tick()
    {
        var now = Now;
        TraceFps(now);
        var dt = Math.Clamp(now - _last, 0, 0.05);
        _last = now;

        Think(now);

        if (now >= _nextChecks)
        {
            _nextChecks = now + 1;
            // You, idle or back (no keys or clicks are read, only the time since the last input).
            var idle = Native.UserIdleSeconds() > SleepAfterSeconds;
            if (idle != _userIdle)
            {
                _userIdle = idle;
                _bus.Publish(PetEvent.Now(idle ? "user.idle" : "user.back"));
            }
            _refreshRate = FrameClock.RefreshRate(Screen.FromPoint(new Point((int)_clawd.X, (int)_clawd.Y)));
            // Out of the way of full-screen games and videos (cheap check; full game handling is M4).
            var fullScreen = Native.SomethingIsFullScreen();
            if (fullScreen != _hiddenForFullScreen)
            {
                _hiddenForFullScreen = fullScreen;
                if (fullScreen) { base.Hide(); _drawer.Hide(); }
                else if (!_paused && !_stored) { base.Show(); _lastKey = ""; }
            }
            if (Visible && !_drawer.Busy) Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }
        if (_paused || _hiddenForFullScreen)
        {
            foreach (var mini in _minis) mini.Hide();
            if (_drawer.Visible) _drawer.Hide();
            _clock.Fps = 1; // just keep checking whether he may come back
            return;
        }

        if (_stored)
        {
            // In his drawer: nothing is drawn while it's shut, only the edge is watched for the mouse.
            foreach (var mini in _minis) mini.Hide();
            var drawerBusy = StepDrawer(now, dt);
            _clock.Fps = drawerBusy || (_drawer.ShowingRoom && _clawd.Pace == Pace.Motion) ? Math.Min(_refreshRate, 144)
                : _drawer.ShowingRoom && _clawd.Pace == Pace.Busy ? 30 : 10;
            return;
        }

        var dpi = Native.DpiAt((int)_clawd.X, (int)_clawd.Y);
        _clawd.Scale = Math.Max(1, (int)Math.Round(SizeLevel * dpi / 96.0, MidpointRounding.AwayFromZero));
        _clawd.Update(dt, now, Cursor.Position);
        Render();
        var minisBusy = StepMinis(now, dt);
        if (_stored) return; // just went in
        var drawerMoving = _drawerEnabled && StepDrawer(now, dt);
        _clock.Fps = _clawd.Pace switch
        {
            _ when drawerMoving => Math.Min(_refreshRate, 144),
            Pace.Motion => Math.Min(_refreshRate, 144),
            Pace.Busy => 30,
            _ when minisBusy => 30,
            _ => 10,
        };
    }

    /// <summary>Hands queued events to the brain, lets it think, and starts any new move it picked.</summary>
    private void Think(double now)
    {
        while (_events.TryDequeue(out var e))
        {
            _brain.Handle(e);
            if (e.Type == "audio.beat" && e.Data?.GetValueOrDefault("bpm") is { } bpm
                && double.TryParse(bpm, System.Globalization.CultureInfo.InvariantCulture, out var perMinute))
                _clawd.MusicBeat(now, perMinute);
        }
        _brain.Tick(DateTimeOffset.Now);

        var choice = _brain.Current;
        var id = choice?.Id ?? 0;
        if (id == _performing) return;
        _performing = id;
        var move = choice?.Move ?? Moves.Idle;
        UseFurniture(move);
        _clawd.Perform(move, choice?.Variant ?? Variants.Normal, now, choice?.Reaction.Staged ?? true);
        // Something needs you while he's shut in: the drawer rattles.
        if (_stored && choice is { } c && (c.Move == Moves.Wave || c.Reaction.Priority >= 80)) _drawer.Rattle(now);
    }

    /// <summary>The prop name of a model's hat.</summary>
    public static string? HatFor(string? model) => Models.Family(model) switch
    {
        ModelFamily.Opus => "hat.opus",
        ModelFamily.Sonnet => "hat.sonnet",
        ModelFamily.Haiku => "hat.haiku",
        ModelFamily.Fable => "hat.fable",
        _ => null,
    };

    /// <summary>
    /// Keeps the buddies and clones in step with Claude Code and beside him: clones on one side, buddies on
    /// the other, waiting on the ground while he's carried or flying. Returns whether any of them is busy.
    /// </summary>
    private bool StepMinis(double now, double dt)
    {
        if (Presence is { } presence && now >= _nextPresence)
        {
            _nextPresence = now + 0.25;
            var p = presence();
            _clawd.Hat = ShowHats ? HatFor(p.Model) : null;
            _clawd.Tempo = Models.Tempo(Models.Family(p.Model));
            Sync(ShowClones ? p.Clones : [], clone: true, now);
            Sync(ShowBuddies ? p.Buddies : [], clone: false, now);
        }
        if (_minis.Count == 0) return false;

        if (_clawd.Activity is not (Activity.Held or Activity.Airborne) || double.IsNaN(_groundY)) _groundY = _clawd.Y;
        // Clones trail behind him: the side away from where he last went.
        if (!double.IsNaN(_lastPetX) && Math.Abs(_clawd.X - _lastPetX) > 0.5) _behind = -Math.Sign(_clawd.X - _lastPetX);
        _lastPetX = _clawd.X;

        var s = _clawd.Scale;
        var buddyScale = Math.Max(1, s - 1);
        var cloneScale = Math.Max(1, s - 2);
        var area = Screen.FromPoint(new Point((int)_clawd.X, (int)_clawd.Y)).WorkingArea;
        var busy = false;
        int clones = 0, buddies = 0;
        var cloneCount = _minis.Count(m => m.IsClone);
        foreach (var mini in _minis.ToArray())
        {
            if (mini.Gone)
            {
                _minis.Remove(mini);
                mini.Close();
                mini.Dispose();
                continue;
            }
            int ms, side;
            double offset, follow;
            if (mini.IsClone)
            {
                // Ducklings: small, close behind him, each a little slower to follow than the one before.
                var slot = clones++;
                ms = cloneScale;
                side = _behind;
                offset = 10 * s + 7 * ms + slot * 13 * ms;
                follow = 6 / (1 + 0.4 * slot);
            }
            else
            {
                // Buddies: a step apart on his right (they don't swap sides as he moves); past the clones if
                // those trail on the same side.
                var slot = buddies++;
                ms = buddyScale;
                side = 1;
                offset = 10 * s + 18 * ms + slot * 22 * ms + (_behind == 1 ? cloneCount * 13 * cloneScale : 0);
                follow = 2.5;
            }
            var x = _clawd.X + side * offset;
            if (x < area.Left + 10 * ms || x > area.Right - 10 * ms) x = _clawd.X - side * offset; // no room: other side
            if (!mini.Visible) mini.Show();
            mini.Fade = _opacity;
            mini.Step(now, dt, x, _groundY, ms, _clawd.X, follow);
            busy |= mini.Busy;
        }
        return busy;
    }

    private void Sync(IReadOnlyList<Mini> wanted, bool clone, double now)
    {
        foreach (var mini in _minis.Where(m => m.IsClone == clone))
        {
            if (wanted.FirstOrDefault(w => w.Id == mini.Id) is { } update)
            {
                mini.Mini = update;
                if (!clone) mini.Hat = ShowHats ? HatFor(update.Model) : null;
            }
            else
            {
                mini.Leave(now);
            }
        }
        foreach (var w in wanted.Where(w => !_minis.Any(m => m.IsClone == clone && m.Id == w.Id)))
            _minis.Add(new MiniWindow(w, clone, now) { Hat = clone || !ShowHats ? null : HatFor(w.Model) });
    }

    private void Render()
    {
        var s = _clawd.Scale;
        var look = _clawd.Look;
        var (feetX, feetY) = ClawdArt.Feet(look.Legs);
        var fx = (MarginX + feetX) * s;
        var fy = (MarginTop + feetY) * s;
        var originX = (int)Math.Round(_clawd.X - fx);
        var originY = (int)Math.Round(_clawd.Y - fy);

        // Skip identical frames (most idle ticks): no drawing, no window update.
        var key = $"{look}|{s}|{originX}|{originY}|{_clawd.Angle:F1}|{_clawd.Squash:F2}|{_clawd.Particles.Count}";
        if (key == _lastKey && _clawd.Particles.Count == 0) return;
        _lastKey = key;

        var w = (_art.Width + 2 * MarginX) * s;
        var h = (_art.Height + MarginTop + MarginBottom) * s;
        var g = _surface.Ensure(w, h);
        g.ResetTransform();
        g.Clear(Color.Transparent);
        _painter.Paint(g, _clawd, originX, originY);
        _surface.Present(Handle, originX, originY, _opacity);
    }

    // Opt-in diagnostics: set MINICLAWD_FPS_LOG to a file path to log frames per second and activity.
    private static readonly string? FpsLog = Environment.GetEnvironmentVariable("MINICLAWD_FPS_LOG");
    private int _framesThisSecond;
    private double _fpsSecond;

    private void TraceFps(double now)
    {
        if (FpsLog is null) return;
        _framesThisSecond++;
        if (now - _fpsSecond < 1) return;
        File.AppendAllText(FpsLog, $"{now:F1}s {_framesThisSecond} fps {_clawd.Activity} refresh={_refreshRate}{Environment.NewLine}");
        _framesThisSecond = 0;
        _fpsSecond = now;
    }

    // ---- Mouse: grab anywhere on him, throw, or right-click for the menu -------------------------

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            _clawd.Grab(Now, Cursor.Position);
            _clock.Fps = Math.Min(_refreshRate, 144); // follow the cursor tightly while held
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_clawd.IsHeld)
        {
            _clawd.DragTo(Now, Cursor.Position); // sampled for the throw; drawn on the next frame
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left) ReleaseAt(Cursor.Position);
        else if (e.Button == MouseButtons.Right) MenuRequested?.Invoke(this, Cursor.Position);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (_clawd.IsHeld && !Capture && !_stored) ReleaseAt(Cursor.Position);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _subscription.Dispose();
            _clock.Dispose();
            foreach (var mini in _minis) mini.Dispose();
            _painter.Dispose();
            _drawer.Dispose();
        }
        _surface.Dispose();
        base.Dispose(disposing);
    }
}
