using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using MiniClawd.Brain;

namespace MiniClawd.Body;

/// <summary>
/// A small Clawd beside Mini Clawd: a buddy for another running Claude Code session (wearing its model's hat),
/// or a see-through clone for a subagent. It shows what its session is doing, follows him around, pops in
/// when it starts and shrinks away when it's done. Click-through; driven by <see cref="PetWindow"/>'s clock.
/// </summary>
public sealed class MiniWindow : Form
{
    private const double PopSeconds = 0.25, Follow = 5;

    private readonly ClawdArt _art = ClawdArt.Load();
    private readonly uint[] _frame;
    private readonly Bitmap _sprite;
    private readonly ImageAttributes _crisp = new();
    private readonly LayeredSurface _surface = new();
    private readonly Random _rng = new();
    private readonly double _born;
    private double _leaving = -1, _nextBlink, _blinkUntil, _x = double.NaN, _y;
    private string _lastKey = "";

    public string Id { get; }
    public bool IsClone { get; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Mini Mini { get; set; }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? Hat { get; set; }

    /// <summary>Busy: popping, moving or animating (the pet keeps the clock fast for it).</summary>
    public bool Busy { get; private set; }

    public bool Gone => _leaving >= 0 && _lastNow - _leaving > PopSeconds;
    private double _lastNow;

    public MiniWindow(Mini mini, bool clone, double now)
    {
        Id = mini.Id;
        Mini = mini;
        IsClone = clone;
        _born = now;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(1, 1);
        Text = clone ? "Mini Clawd clone" : "Mini Clawd buddy";
        _frame = new uint[_art.Width * _art.Height];
        _sprite = new Bitmap(_art.Width, _art.Height, PixelFormat.Format32bppPArgb);
        _crisp.SetWrapMode(WrapMode.TileFlipXY);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST |
                          Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT; // never in the way of a click
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    public void Leave(double now)
    {
        if (_leaving < 0) _leaving = now;
    }

    /// <summary>Moves toward its spot (feet at targetX, targetY, in screen pixels) and draws if anything changed.</summary>
    public void Step(double now, double dt, double targetX, double targetY, int scale)
    {
        _lastNow = now;
        if (double.IsNaN(_x)) (_x, _y) = (targetX, targetY);
        var k = 1 - Math.Exp(-dt * Follow);
        _x += (targetX - _x) * k;
        _y += (targetY - _y) * k;
        var moving = Math.Abs(targetX - _x) > scale || Math.Abs(targetY - _y) > scale;

        if (now >= _nextBlink)
        {
            _blinkUntil = now + 0.12;
            _nextBlink = now + 2 + _rng.NextDouble() * 4;
        }
        var t = (DateTimeOffset.Now - Mini.Since).TotalSeconds;
        var look = LookFor(Mini.State, t, now < _blinkUntil, moving, now) with { Hat = Hat };

        // Pop in, shrink away.
        var grow = _leaving >= 0 ? 1 - Math.Clamp((now - _leaving) / PopSeconds, 0, 1)
            : Math.Clamp((now - _born) / PopSeconds, 0, 1);
        var size = _leaving >= 0 ? grow : grow < 1 ? 1 + 0.25 * Math.Sin(grow * Math.PI) : 1; // a little overshoot
        var hop = moving ? Math.Abs(Math.Sin(now * 14)) * 2 * scale : 0;
        Busy = moving || grow < 1 || Mini.State is WorkState.Working or WorkState.Waiting or WorkState.Failed;

        var (feetX, feetY) = ClawdArt.Feet(look.Legs);
        var w = _art.Width * scale;
        var h = (_art.Height + 3) * scale;
        var fx = feetX * scale;
        var fy = (feetY + 3) * scale;
        var originX = (int)Math.Round(_x - fx);
        var originY = (int)Math.Round(_y - fy - hop);

        var key = $"{look}|{scale}|{originX}|{originY}|{size:F2}";
        if (key == _lastKey) return;
        _lastKey = key;

        _art.Compose(look, _frame);
        var data = _sprite.LockBits(new Rectangle(0, 0, _art.Width, _art.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        for (var y = 0; y < _art.Height; y++)
            Marshal.Copy((int[])(object)_frame, y * _art.Width, data.Scan0 + y * data.Stride, _art.Width);
        _sprite.UnlockBits(data);

        var g = _surface.Ensure(w, h);
        g.ResetTransform();
        g.Clear(Color.Transparent);
        if (size > 0.01)
        {
            g.TranslateTransform((float)fx, (float)fy);
            g.ScaleTransform((float)(scale * size), (float)(scale * size));
            g.TranslateTransform((float)-feetX, (float)-feetY);
            g.DrawImage(_sprite, new Rectangle(0, 0, _art.Width, _art.Height), 0, 0, _art.Width, _art.Height, GraphicsUnit.Pixel, _crisp);
            g.ResetTransform();
        }
        _surface.Present(Handle, originX, originY, IsClone ? (byte)170 : (byte)255);
    }

    /// <summary>What its session is doing, in a pose: typing away, thinking, waving for you, cheering, fretting.</summary>
    internal static ClawdLook LookFor(WorkState state, double t, bool blinking, bool moving, double now)
    {
        var eyes = blinking ? EyeStyle.Blink : EyeStyle.Open;
        if (moving) return new ClawdLook(Legs: (int)(now / 0.14) % 2 == 0 ? LegPose.Walk1 : LegPose.Walk2, Eyes: eyes);
        return state switch
        {
            WorkState.Working => new ClawdLook(
                (int)(t / 0.18) % 2 == 0 ? ArmPose.Type1 : ArmPose.Type2, LegPose.TurnSit, eyes, LookX: -1,
                Prop: (int)(t / 0.5) % 2 == 0 ? "laptop.open" : "laptop.open2", Turned: true),
            WorkState.Thinking => new ClawdLook(Eyes: eyes, LookX: (int)(t / 1.4) % 3 - 1, LookY: -1),
            WorkState.Waiting => new ClawdLook(RightArm: (int)(t / 0.3) % 2 == 0 ? ArmPose.Up : ArmPose.Out, Eyes: EyeStyle.Happy),
            WorkState.Done => new ClawdLook(t < 3 ? ArmPose.Up : ArmPose.Down, t < 3 ? LegPose.Stand : LegPose.Tuck,
                t < 3 ? EyeStyle.Happy : eyes),
            WorkState.Failed => new ClawdLook(ArmPose.Up, Eyes: EyeStyle.Wide, LookX: (int)(t * 7) % 3 - 1),
            _ => new ClawdLook(ArmPose.Down, LegPose.Tuck, eyes),
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _sprite.Dispose();
            _crisp.Dispose();
        }
        _surface.Dispose();
        base.Dispose(disposing);
    }
}
