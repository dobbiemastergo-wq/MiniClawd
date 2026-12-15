// Films short looping GIFs of Mini Clawd's reactions for the website: his real body, props, hats and
// effects (thought dots, confetti, notes), run frame by frame off screen on a transparent background.
// Writes site/img/poses/<name>.gif with ffmpeg.
// Usage (from the repo root):  dotnet run tools/FilmPoses.cs -- [frames-folder]
#:property TargetFramework=net10.0-windows
#:property UseWindowsForms=true
#:property PublishAot=false
#:property AllowUnsafeBlocks=true
#:project ../src/MiniClawd.Body/MiniClawd.Body.csproj

using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using MiniClawd.Body;
using MiniClawd.Brain;

var framesRoot = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "MiniClawdPoses");
var outDir = Path.Combine("site", "img", "poses");
Directory.CreateDirectory(outDir);

const int S = 4, Fps = 15, Steps = 4;    // 4 screen pixels per art pixel; 15 frames a second, 4 physics steps each
const int RoomW = 64, RoomH = 48, Floor = 42; // in art pixels: room for hats, bubbles and confetti above him
var painter = new ClawdPainter(ClawdArt.Load());

// name, what to do at the start, seconds to film, and an optional hat. Each starts after a short idle warm-up.
var poses = new (string Name, Action<Clawd, double> Start, double Seconds, string? Hat, Action<Clawd, double, double>? Tick)[]
{
    ("held", (c, now) => c.Grab(now, Swing(0)), 2.4, null, (c, now, t) => c.DragTo(now, Swing(t))),
    ("look", (c, now) => c.Perform(Moves.Look, Variants.Normal, now), 3.2, null, null),
    ("juggle", (c, now) => c.Perform(Moves.Juggle, Variants.Normal, now, staged: false), 2.4, null, null),
    ("dizzy", (c, now) => c.Perform(Moves.Dizzy, Variants.Normal, now), 2.0, null, null),
    ("dance", (c, now) => c.Perform(Moves.Dance, Variants.Happy, now), 2.0, null, (c, now, t) => { if (Beat(t)) c.MusicBeat(now, 120); }),
    ("sleep", (c, now) => c.Perform(Moves.Sleep, Variants.Normal, now, staged: false), 3.2, null, null),
    // Claude Code at work.
    ("think", (c, now) => c.Perform(Moves.Think, Variants.Normal, now, staged: false), 2.8, "hat.opus", null),
    ("read", (c, now) => c.Perform(Moves.Read, Variants.Normal, now, staged: false), 2.4, "hat.opus", null),
    ("hammer", (c, now) => c.Perform(Moves.Hammer, Variants.Normal, now, staged: false), 1.6, "hat.opus", null),
    ("laptop", (c, now) => c.Perform(Moves.Laptop, Variants.Normal, now, staged: false), 1.6, "hat.opus", null),
    ("magnify", (c, now) => c.Perform(Moves.Magnify, Variants.Normal, now, staged: false), 2.4, "hat.opus", null),
    ("binoculars", (c, now) => c.Perform(Moves.Binoculars, Variants.Normal, now, staged: false), 2.4, "hat.opus", null),
    ("wave", (c, now) => c.Perform(Moves.Wave, Variants.Normal, now, staged: false), 2.0, "hat.opus", null),
    ("celebrate", (c, now) => c.Perform(Moves.Celebrate, Variants.Happy, now), 2.4, "hat.opus", null),
    // A hat per model.
    ("opus", (c, now) => c.Perform(Moves.Idle, Variants.Normal, now), 2.4, "hat.opus", null),
    ("sonnet", (c, now) => c.Perform(Moves.Idle, Variants.Normal, now), 2.4, "hat.sonnet", null),
    ("haiku", (c, now) => c.Perform(Moves.Idle, Variants.Normal, now), 2.4, "hat.haiku", null),
    ("fable", (c, now) => c.Perform(Moves.Idle, Variants.Normal, now), 2.4, "hat.fable", null),
};

// Held: grabbed by his top, lifted a little, then swung side to side (the cursor itself isn't drawn).
static Point Swing(double t) => new(RoomW * S / 2 + (int)(Math.Sin(t * 4.5) * 7 * S),
    (int)((Floor - 12) * S - Math.Min(t / 0.3, 1) * 8 * S + Math.Cos(t * 9) * 1.5 * S));
static bool Beat(double t) => (int)(t * Fps * Steps) % (Fps * Steps / 2) == 0; // every half second

var filter = "split[a][b];[a]palettegen=max_colors=64:reserve_transparent=1:stats_mode=full[p];[b][p]paletteuse=dither=none:alpha_threshold=128";
foreach (var (name, start, seconds, hat, tick) in poses)
{
    var clawd = new Clawd { Scale = S, Hat = hat };
    clawd.EnterRoom(new Rectangle(0, 0, RoomW * S, RoomH * S), [new Platform(0, RoomW * S, Floor * S, 0)], RoomW * S / 2, Floor * S);
    var dt = 1.0 / (Fps * Steps);
    var away = new Point(-1000, -1000);
    double now = 0;
    for (; now < 1.5; now += dt) clawd.Update(dt, now, away);
    start(clawd, now);

    var frames = new List<Bitmap>();
    var t0 = now;
    while (now - t0 < seconds)
    {
        for (var s = 0; s < Steps; s++)
        {
            tick?.Invoke(clawd, now, now - t0);
            clawd.Update(dt, now, clawd.IsHeld ? Swing(now - t0) : away);
            now += dt;
        }
        var frame = new Bitmap(RoomW * S, RoomH * S, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(frame))
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.SmoothingMode = SmoothingMode.None;
            g.Clear(Color.Transparent);
            painter.Paint(g, clawd, 0, 0);
        }
        frames.Add(frame);
    }

    // Crop every frame to what any of them shows, so he doesn't jump inside the GIF.
    var box = Rectangle.Empty;
    foreach (var f in frames) box = box.IsEmpty ? Bounds(f) : Rectangle.Union(box, Bounds(f));
    box.Inflate(S, S);
    // Confetti and Z's can fly far: keep at most 46 × 36 art pixels around him, so he stays the same size as the rest.
    if (box.Width > 46 * S) box = new Rectangle(RoomW * S / 2 - 23 * S, box.Y, 46 * S, box.Height);
    if (box.Height > 36 * S) box = new Rectangle(box.X, box.Bottom - 36 * S, box.Width, 36 * S);
    box.Intersect(new Rectangle(0, 0, RoomW * S, RoomH * S));

    var dir = Path.Combine(framesRoot, name);
    if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    Directory.CreateDirectory(dir);
    for (var i = 0; i < frames.Count; i++)
    {
        using var cut = frames[i].Clone(box, PixelFormat.Format32bppArgb);
        cut.Save(Path.Combine(dir, $"f{i:000}.png"), ImageFormat.Png);
        frames[i].Dispose();
    }

    var gif = Path.Combine(outDir, name + ".gif");
    using var ff = Process.Start(new ProcessStartInfo("ffmpeg",
        ["-y", "-loglevel", "error", "-framerate", $"{Fps}", "-i", Path.Combine(dir, "f%03d.png"), "-filter_complex", filter, "-gifflags", "-offsetting", "-loop", "0", gif])
    { UseShellExecute = false })!;
    ff.WaitForExit();
    Console.WriteLine($"{name}: {box.Width}x{box.Height}, {frames.Count} frames, {new FileInfo(gif).Length / 1024} KB");
}

static Rectangle Bounds(Bitmap b)
{
    int l = b.Width, t = b.Height, r = -1, bo = -1;
    var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
    unsafe
    {
        for (var y = 0; y < b.Height; y++)
        {
            var row = (uint*)((byte*)data.Scan0 + y * data.Stride);
            for (var x = 0; x < b.Width; x++)
                if (row[x] >> 24 > 0) { l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); bo = Math.Max(bo, y); }
        }
    }
    b.UnlockBits(data);
    return r < 0 ? Rectangle.Empty : Rectangle.FromLTRB(l, t, r + 1, bo + 1);
}
