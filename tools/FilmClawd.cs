// Films Mini Clawd on a made-up desktop for the README GIF: his real body, physics and art, run frame by frame
// off screen (nothing of your own screen is captured). Writes PNG frames, then turns them into docs/demo.gif with
// ffmpeg if it's installed.
// Usage (from the repo root):  dotnet run tools/FilmClawd.cs -- [frames-folder]
#:property TargetFramework=net10.0-windows
#:property UseWindowsForms=true
#:property PublishAot=false
#:project ../src/MiniClawd.Body/MiniClawd.Body.csproj

using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using MiniClawd.Body;
using MiniClawd.Brain;

var framesDir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "MiniClawdFilm");
if (Directory.Exists(framesDir)) Directory.Delete(framesDir, recursive: true);
Directory.CreateDirectory(framesDir);

const int W = 600, H = 300, S = 4, Fps = 25, Steps = 2; // 2 physics steps per frame
const int TaskbarTop = H - 34;
var window = Rectangle.FromLTRB(170, 130, 440, TaskbarTop + 40); // a made-up app window, below the taskbar's top

var clawd = new Clawd { Scale = S };
var painter = new ClawdPainter(ClawdArt.Load());
var platforms = new List<Platform>
{
    new(0, W, TaskbarTop, 0),                        // the taskbar
    new(window.Left, window.Right, window.Top, -1),  // the window's top edge
};
clawd.EnterRoom(new Rectangle(0, 0, W, H), platforms, 90, 120);

// ---- The script: what happens when (seconds) ----
Point? cursor = null;
var notes = false;
var timeline = new List<(double At, Action<double> Do)>();
void At(double t, Action<double> a) => timeline.Add((t, a));
Point Lerp(Point a, Point b, double f) => new((int)(a.X + (b.X - a.X) * f), (int)(a.Y + (b.Y - a.Y) * f));

const double Warmup = 1.5;
At(0.2, now => clawd.Perform(Moves.Look, Variants.Normal, now));
At(1.4, now => clawd.Perform(Moves.Walk, Variants.Normal, now));
At(3.0, now => clawd.Perform(Moves.Idle, Variants.Normal, now));
// The cursor comes in, grabs him, swings him and tosses him onto the window.
Point grabAt = default;
At(3.0, now => cursor = new Point(W - 40, 60));
At(3.1, now => { });
At(3.9, now =>
{
    grabAt = new Point((int)clawd.X, (int)(clawd.Y - 7 * S));
    cursor = grabAt;
    clawd.Grab(now, grabAt);
});
var dragPath = new[] { new Point(0, 0), new Point(20, -60), new Point(60, -120), new Point(110, -150), new Point(150, -170) };
for (var i = 1; i <= 20; i++)
{
    var f = i / 20.0;
    At(4.1 + f * 0.9, now =>
    {
        var seg = Math.Min(dragPath.Length - 2, (int)(f * (dragPath.Length - 1)));
        var local = f * (dragPath.Length - 1) - seg;
        var p = Lerp(dragPath[seg], dragPath[seg + 1], local);
        cursor = new Point(grabAt.X + p.X, grabAt.Y + p.Y);
        clawd.DragTo(now, cursor.Value);
    });
}
At(5.05, now => clawd.Release(now, cursor!.Value));
At(5.6, now => cursor = null);
// Music: notes rise, he dances on the window to the beat.
At(6.8, now =>
{
    notes = true;
    clawd.Perform(Moves.Dance, Variants.Happy, now);
});
for (var t = 6.8; t < 10.4; t += 0.5) At(t, now => clawd.MusicBeat(now, 120));
At(10.4, now =>
{
    notes = false;
    clawd.Perform(Moves.Idle, Variants.Normal, now);
});
// Claude Code: his hat, thinking, an edit, done!
At(10.8, now =>
{
    clawd.Hat = "hat.opus";
    clawd.Perform(Moves.Think, Variants.Normal, now, staged: false);
});
At(12.4, now => clawd.Perform(Moves.Hammer, Variants.Normal, now, staged: false));
At(14.2, now => clawd.Perform(Moves.Celebrate, Variants.Happy, now));
const double End = 16.6;
timeline.Sort((a, b) => a.At.CompareTo(b.At));

// ---- Drawing ----
using var frame = new Bitmap(W, H, PixelFormat.Format32bppPArgb);
using var g = Graphics.FromImage(frame);
g.InterpolationMode = InterpolationMode.NearestNeighbor;
g.PixelOffsetMode = PixelOffsetMode.Half;
g.SmoothingMode = SmoothingMode.None;
var rng = new Random(7);
var stars = Enumerable.Range(0, 24).Select(_ => new Point(rng.Next(W), rng.Next(TaskbarTop - 40))).ToArray();
using var noteFont = new Font("Segoe UI Symbol", 16f, FontStyle.Bold, GraphicsUnit.Pixel);
using var labelFont = new Font("Segoe UI", 11f, GraphicsUnit.Pixel);

void Backdrop(double t)
{
    using (var sky = new LinearGradientBrush(new Rectangle(0, 0, W, TaskbarTop), Color.FromArgb(0x3B, 0x4A, 0x7A), Color.FromArgb(0xE8, 0x9F, 0x8A), 90f))
        g.FillRectangle(sky, 0, 0, W, TaskbarTop);
    foreach (var s in stars) g.FillRectangle(Brushes.White, s.X, s.Y / 2, 2, 2);

    // The app window: title bar, three dots, some "text" lines.
    using (var shadow = new SolidBrush(Color.FromArgb(60, 0, 0, 0))) g.FillRectangle(shadow, window.X + 6, window.Y + 6, window.Width, window.Height);
    g.FillRectangle(new SolidBrush(Color.FromArgb(0xF7, 0xF4, 0xEE)), window);
    g.FillRectangle(new SolidBrush(Color.FromArgb(0xE2, 0xDC, 0xD2)), window.X, window.Y, window.Width, 18);
    Color[] dots = [Color.FromArgb(0xE8, 0x6A, 0x5C), Color.FromArgb(0xF2, 0xC1, 0x4E), Color.FromArgb(0x6F, 0xC2, 0x76)];
    for (var i = 0; i < 3; i++) g.FillRectangle(new SolidBrush(dots[i]), window.Right - 14 - i * 12, window.Y + 6, 7, 7);
    var lines = (int)Math.Clamp((t - 12.4) * 10, 0, 9); // lines appear while he "edits"
    for (var i = 0; i < 9; i++)
    {
        var w = 60 + (i * 53 % 140);
        var c = i < lines || t < 12.4 ? Color.FromArgb(0xC9, 0xC1, 0xB4) : Color.FromArgb(0xEC, 0xE7, 0xDE);
        if (i >= 5 && t < 12.4) c = Color.FromArgb(0xEC, 0xE7, 0xDE);
        g.FillRectangle(new SolidBrush(c), window.X + 16, window.Y + 30 + i * 12, w, 5);
    }

    // The taskbar.
    g.FillRectangle(new SolidBrush(Color.FromArgb(0x20, 0x22, 0x2A)), 0, TaskbarTop, W, H - TaskbarTop);
    for (var i = 0; i < 5; i++)
        g.FillRectangle(new SolidBrush(Color.FromArgb(i == 2 ? 0x6A : 0x44, 0x48, 0x55)), W / 2 - 70 + i * 30, TaskbarTop + 9, 18, 18);
    g.DrawString(t < 10.8 ? "" : t < 14.2 ? "Claude Code: working…" : "Claude Code: done!", labelFont, Brushes.Gainsboro, 12, TaskbarTop + 11);
}

void Notes(double t)
{
    if (!notes) return;
    for (var i = 0; i < 3; i++)
    {
        var age = (t * 0.8 + i / 3.0) % 1;
        var x = window.Right - 30 - i * 16 + (float)Math.Sin((t + i) * 3) * 4;
        var y = window.Top - 10 - (float)age * 60;
        using var b = new SolidBrush(Color.FromArgb((int)(255 * (1 - age)), 0xFF, 0xD8, 0x4A));
        g.DrawString(i % 2 == 0 ? "♪" : "♫", noteFont, b, x, y);
    }
}

void Cursor(Point p)
{
    Point[] arrow = [new(0, 0), new(0, 17), new(4, 13), new(7, 20), new(10, 19), new(7, 12), new(12, 12)];
    var shape = arrow.Select(a => new Point(p.X + a.X, p.Y + a.Y)).ToArray();
    g.FillPolygon(Brushes.White, shape);
    g.DrawPolygon(Pens.Black, shape);
}

// ---- Run ----
double now = 0;
var next = 0;
var dt = 1.0 / (Fps * Steps);
var away = new Point(-1000, -1000);
for (; now < Warmup; now += dt) clawd.Update(dt, now, away); // he drops in and settles before filming starts
var frameNo = 0;
while (now < Warmup + End)
{
    for (var s = 0; s < Steps; s++)
    {
        var t = now - Warmup;
        while (next < timeline.Count && timeline[next].At <= t) timeline[next++].Do(now);
        clawd.Update(dt, now, cursor ?? away);
        now += dt;
    }
    var tt = now - Warmup;
    Backdrop(tt);
    Notes(tt);
    painter.Paint(g, clawd, 0, 0);
    if (cursor is { } c) Cursor(c);
    frame.Save(Path.Combine(framesDir, $"f{frameNo++:0000}.png"), ImageFormat.Png);
}
Console.WriteLine($"{frameNo} frames -> {framesDir}");

// ---- GIF ----
var gif = Path.Combine("docs", "demo.gif");
var filter = $"fps={Fps},split[a][b];[a]palettegen=max_colors=128:stats_mode=diff[p];[b][p]paletteuse=dither=none:diff_mode=rectangle";
try
{
    using var ff = Process.Start(new ProcessStartInfo("ffmpeg",
        ["-y", "-loglevel", "error", "-framerate", $"{Fps}", "-i", Path.Combine(framesDir, "f%04d.png"), "-filter_complex", filter, "-loop", "0", gif])
    { UseShellExecute = false })!;
    ff.WaitForExit();
    Console.WriteLine(ff.ExitCode == 0 ? $"{gif}: {new FileInfo(gif).Length / 1024} KB" : "ffmpeg failed");
}
catch (System.ComponentModel.Win32Exception)
{
    Console.WriteLine("ffmpeg isn't installed; the frames are ready to turn into a GIF.");
}
