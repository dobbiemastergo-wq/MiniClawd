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
    private readonly uint[] _frame;
    private readonly Bitmap _sprite;
    private readonly ImageAttributes _crisp = new();
    private readonly SolidBrush _brush = new(Color.Transparent);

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
    private readonly Palette _palette = Art.Palette;

    /// <summary>Sprite pixels are drawn this many screen pixels wide at 100% display scaling.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SizeLevel { get; set; } = 3;

    /// <summary>What Claude Code is up to (his hat, buddies and clones); read a few times a second.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<ClaudePresence>? Presence { get; set; }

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

        _frame = new uint[_art.Width * _art.Height];
        _sprite = new Bitmap(_art.Width, _art.Height, PixelFormat.Format32bppPArgb);
        _crisp.SetWrapMode(WrapMode.TileFlipXY); // no half-transparent fringe on the sprite's edges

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
    }

    /// <summary>Drop him back onto the main screen (e.g. if he got lost).</summary>
    public void Respawn()
    {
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
            if (value) { base.Hide(); _clock.Fps = 1; }
            else if (!_hiddenForFullScreen) { base.Show(); _lastKey = ""; }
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
                if (fullScreen) base.Hide();
                else if (!_paused) { base.Show(); _lastKey = ""; }
            }
            if (Visible) Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }
        if (_paused || _hiddenForFullScreen)
        {
            foreach (var mini in _minis) mini.Hide();
            _clock.Fps = 1; // just keep checking whether he may come back
            return;
        }

        var dpi = Native.DpiAt((int)_clawd.X, (int)_clawd.Y);
        _clawd.Scale = Math.Max(1, (int)Math.Round(SizeLevel * dpi / 96.0, MidpointRounding.AwayFromZero));
        _clawd.Update(dt, now, Cursor.Position);
        Render();
        var minisBusy = StepMinis(now, dt);
        _clock.Fps = _clawd.Pace switch
        {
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
        _clawd.Perform(choice?.Move ?? Moves.Idle, choice?.Variant ?? Variants.Normal, now, choice?.Reaction.Staged ?? true);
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
            _clawd.Hat = HatFor(p.Model);
            _clawd.Tempo = Models.Tempo(Models.Family(p.Model));
            Sync(p.Clones, clone: true, now);
            Sync(p.Buddies, clone: false, now);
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
                if (!clone) mini.Hat = HatFor(update.Model);
            }
            else
            {
                mini.Leave(now);
            }
        }
        foreach (var w in wanted.Where(w => !_minis.Any(m => m.IsClone == clone && m.Id == w.Id)))
            _minis.Add(new MiniWindow(w, clone, now) { Hat = clone ? null : HatFor(w.Model) });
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

        _art.Compose(look, _frame);
        var data = _sprite.LockBits(new Rectangle(0, 0, _art.Width, _art.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        for (var y = 0; y < _art.Height; y++)
            Marshal.Copy((int[])(object)_frame, y * _art.Width, data.Scan0 + y * data.Stride, _art.Width);
        _sprite.UnlockBits(data);

        g.ResetTransform();
        g.Clear(Color.Transparent);

        // Feet → squash → tilt around the pivot (the grab point while he's held) → place in the window.
        var (px, py) = _clawd.Pivot;
        var squash = _clawd.Squash;
        g.TranslateTransform((float)(fx + px), (float)(fy + py));
        if (_clawd.Angle != 0) g.RotateTransform((float)_clawd.Angle);
        g.TranslateTransform((float)-px, (float)-py);
        g.ScaleTransform((float)(s * (1 - squash * 0.6)), (float)(s * (1 + squash)));
        g.TranslateTransform((float)-feetX, (float)-feetY);
        g.DrawImage(_sprite, new Rectangle(0, 0, _art.Width, _art.Height), 0, 0, _art.Width, _art.Height, GraphicsUnit.Pixel, _crisp);
        g.ResetTransform();

        foreach (var p in _clawd.Particles) DrawParticle(g, p, originX, originY, s);

        _surface.Present(Handle, originX, originY);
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

    private static readonly string[] ZGlyph = ["####", "..#.", ".#..", "####"];
    private static readonly string[] HeartGlyph = [".#.#.", "#####", ".###.", "..#.."];
    private static readonly string[] SweatGlyph = [".#", "##", "##"];
    private static readonly string[] SparkGlyph = ["#", "#", "#", ".", "#"];
    private static readonly string[] StarGlyph = [".#.", "###", ".#."];
    private static readonly string[] NoteGlyph = ["..##", "..#.", ".##.", ".##."];
    private static readonly string[] BubbleGlyph = [".#.", "#.#", ".#."];

    private void DrawParticle(Graphics g, Particle p, int originX, int originY, int s)
    {
        var fade = 1 - p.Age / p.Life;
        var x = (float)Math.Round(p.X - originX);
        var y = (float)Math.Round(p.Y - originY);
        var glyphPixel = Math.Max(1, (s + 1) / 2);
        var late = (int)(255 * Math.Min(1, fade * 3)); // solid, fading out over the last third

        switch (p.Kind)
        {
            case ParticleKind.Dust:
                Fill(g, x, y, s, 200 * fade, _palette['g']);
                break;
            case ParticleKind.Puff:
                Fill(g, x, y, s, 170 * fade, _palette['g']);
                break;
            case ParticleKind.Confetti:
                Fill(g, x, y, s, late, p.Colour);
                break;
            case ParticleKind.Z:
                // The z grows as it floats up.
                Glyph(g, ZGlyph, x, y, Math.Max(1, s / 2) * (p.Age < 0.8 ? 1 : 2), 230 * Math.Min(1, fade * 1.5), _palette['z']);
                break;
            case ParticleKind.Heart:
                Glyph(g, HeartGlyph, x, y, glyphPixel, late, _palette['p']);
                break;
            case ParticleKind.Sweat:
                Glyph(g, SweatGlyph, x, y, glyphPixel, late, _palette['b']);
                break;
            case ParticleKind.Spark:
                Glyph(g, SparkGlyph, x, y, glyphPixel, late, _palette['y']);
                break;
            case ParticleKind.Star:
                Glyph(g, StarGlyph, x, y, glyphPixel, late, _palette['y']);
                break;
            case ParticleKind.Note:
                Glyph(g, NoteGlyph, x, y, glyphPixel, late, _palette['v']);
                break;
            case ParticleKind.Bubble:
                Glyph(g, BubbleGlyph, x, y, glyphPixel, Math.Min(190, late), _palette['b']);
                break;
            case ParticleKind.Thought:
                Fill(g, x, y, s, late, _palette['z']);
                break;
        }
    }

    private void Fill(Graphics g, float x, float y, int size, double alpha, uint argb)
    {
        _brush.Color = Color.FromArgb((int)Math.Clamp(alpha, 0, 255), Color.FromArgb((int)argb));
        g.FillRectangle(_brush, x, y, size, size);
    }

    private void Glyph(Graphics g, string[] glyph, float x, float y, int pixel, double alpha, uint argb)
    {
        _brush.Color = Color.FromArgb((int)Math.Clamp(alpha, 0, 255), Color.FromArgb((int)argb));
        var w = glyph[0].Length * pixel;
        var h = glyph.Length * pixel;
        for (var row = 0; row < glyph.Length; row++)
            for (var col = 0; col < glyph[row].Length; col++)
                if (glyph[row][col] == '#') g.FillRectangle(_brush, x - w / 2f + col * pixel, y - h / 2f + row * pixel, pixel, pixel);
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
        if (e.Button == MouseButtons.Left) _clawd.Release(Now, Cursor.Position);
        else if (e.Button == MouseButtons.Right) MenuRequested?.Invoke(this, Cursor.Position);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (_clawd.IsHeld && !Capture) _clawd.Release(Now, Cursor.Position);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _subscription.Dispose();
            _clock.Dispose();
            foreach (var mini in _minis) mini.Dispose();
            _sprite.Dispose();
            _crisp.Dispose();
            _brush.Dispose();
        }
        _surface.Dispose();
        base.Dispose(disposing);
    }
}
