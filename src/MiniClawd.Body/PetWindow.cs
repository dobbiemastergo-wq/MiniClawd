using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace MiniClawd.Body;

/// <summary>
/// The window Mini Clawd lives in: a small, always-on-top, layered window drawn with per-pixel alpha
/// (<c>UpdateLayeredWindow</c>). Windows sends clicks only to his visible pixels, so everything around
/// him stays click-through. The window follows him around the screen every frame.
/// </summary>
public sealed class PetWindow : Form
{
    // Room around the 22×18 canvas (in sprite pixels) for tilting, squashing, dust and sleepy z's.
    private const int MarginX = 8, MarginTop = 12, MarginBottom = 5;

    private readonly ClawdArt _art = ClawdArt.Load();
    private readonly Clawd _clawd = new();
    private readonly FrameClock _clock;
    private int _refreshRate = 60;
    private readonly Stopwatch _time = Stopwatch.StartNew();
    private readonly uint[] _frame;
    private readonly Bitmap _sprite;
    private readonly ImageAttributes _crisp = new();
    private readonly SolidBrush _brush = new(Color.Transparent);

    private nint _memDc, _dib, _oldBitmap;
    private Bitmap? _surface;
    private Graphics? _g;
    private int _surfaceW, _surfaceH;
    private double _last, _nextChecks;
    private bool _hiddenForFullScreen, _paused;
    private string _lastKey = "";

    /// <summary>Sprite pixels are drawn this many screen pixels wide at 100% display scaling.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SizeLevel { get; set; } = 3;

    /// <summary>Right-click on him: the app shows its menu at this screen point.</summary>
    public event EventHandler<Point>? MenuRequested;

    public PetWindow()
    {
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

        if (now >= _nextChecks)
        {
            _nextChecks = now + 1;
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
            _clock.Fps = 1; // just keep checking whether he may come back
            return;
        }

        var dpi = Native.DpiAt((int)_clawd.X, (int)_clawd.Y);
        _clawd.Scale = Math.Max(1, (int)Math.Round(SizeLevel * dpi / 96.0, MidpointRounding.AwayFromZero));
        _clawd.Update(dt, now, Cursor.Position);
        Render();
        _clock.Fps = _clawd.Pace switch
        {
            Pace.Motion => Math.Min(_refreshRate, 144),
            Pace.Busy => 30,
            _ => 10,
        };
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
        EnsureSurface(w, h);
        var g = _g!;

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

        var dst = new Native.POINT { X = originX, Y = originY };
        var size = new Native.SIZE { Cx = w, Cy = h };
        var src = new Native.POINT();
        var blend = new Native.BLENDFUNCTION
        {
            BlendOp = Native.AC_SRC_OVER, SourceConstantAlpha = 255, AlphaFormat = Native.AC_SRC_ALPHA,
        };
        Native.UpdateLayeredWindow(Handle, 0, ref dst, ref size, _memDc, ref src, 0, ref blend, Native.ULW_ALPHA);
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

    private void DrawParticle(Graphics g, Particle p, int originX, int originY, int s)
    {
        var fade = 1 - p.Age / p.Life;
        var x = (float)Math.Round(p.X - originX);
        var y = (float)Math.Round(p.Y - originY);
        if (p.Kind == ParticleKind.Dust)
        {
            _brush.Color = Color.FromArgb((int)(200 * fade), 0xD8, 0xCF, 0xC4);
            g.FillRectangle(_brush, x, y, s, s);
            return;
        }
        _brush.Color = Color.FromArgb((int)(230 * Math.Min(1, fade * 1.5)), 0x8C, 0x8C, 0xA8);
        var zs = Math.Max(1, s / 2) * (p.Age < 0.8 ? 1 : 2); // the z grows as it floats up
        for (var row = 0; row < 4; row++)
            for (var col = 0; col < 4; col++)
                if (ZGlyph[row][col] == '#') g.FillRectangle(_brush, x + col * zs, y + row * zs, zs, zs);
    }

    private void EnsureSurface(int w, int h)
    {
        if (_g is not null && w == _surfaceW && h == _surfaceH) return;
        FreeSurface();

        var bmi = new Native.BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<Native.BITMAPINFOHEADER>(),
            biWidth = w, biHeight = -h, // top-down
            biPlanes = 1, biBitCount = 32,
        };
        var screen = Native.GetDC(0);
        _memDc = Native.CreateCompatibleDC(screen);
        Native.ReleaseDC(0, screen);
        _dib = Native.CreateDIBSection(_memDc, ref bmi, 0, out var bits, 0, 0);
        _oldBitmap = Native.SelectObject(_memDc, _dib);

        // Draw straight into the DIB's memory: premultiplied ARGB is exactly what UpdateLayeredWindow wants.
        _surface = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, bits);
        _g = Graphics.FromImage(_surface);
        _g.InterpolationMode = InterpolationMode.NearestNeighbor;
        _g.PixelOffsetMode = PixelOffsetMode.Half;
        _g.SmoothingMode = SmoothingMode.None;
        _g.CompositingQuality = CompositingQuality.HighSpeed;
        _surfaceW = w;
        _surfaceH = h;
    }

    private void FreeSurface()
    {
        _g?.Dispose();
        _surface?.Dispose();
        _g = null;
        _surface = null;
        if (_memDc != 0)
        {
            Native.SelectObject(_memDc, _oldBitmap);
            Native.DeleteObject(_dib);
            Native.DeleteDC(_memDc);
            _memDc = _dib = 0;
        }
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
            _clock.Dispose();
            _sprite.Dispose();
            _crisp.Dispose();
            _brush.Dispose();
        }
        FreeSurface();
        base.Dispose(disposing);
    }
}
