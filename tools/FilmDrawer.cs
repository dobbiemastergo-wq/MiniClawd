// Films Mini Clawd inside his drawer for the website: his real body and the real room art, run frame by frame
// off screen. Writes PNG frames, then docs/drawer.gif with ffmpeg if it's installed.
// Usage (from the repo root):  dotnet run tools/FilmDrawer.cs -- [frames-folder]
#:property TargetFramework=net10.0-windows
#:property UseWindowsForms=true
#:property PublishAot=false
#:project ../src/MiniClawd.Body/MiniClawd.Body.csproj

using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using MiniClawd.Body;
using MiniClawd.Brain;

var framesDir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "MiniClawdDrawerFilm");
if (Directory.Exists(framesDir)) Directory.Delete(framesDir, recursive: true);
Directory.CreateDirectory(framesDir);

const int S = 5, Fps = 25, Steps = 2, Board = 3; // room pixels × S; a wooden frame of 3 room pixels
const int RW = HomeCatalogue.RoomWidth, RH = HomeCatalogue.RoomHeight;
const int W = (RW + 2 * Board) * S, H = (RH + 2 * Board) * S;

var art = HomeArt.Load();
var home = new HomeLayout { Wallpaper = "blue", Floor = "planks" };
home.Place("window", 40, 5, art.Size);
home.Place("lights", 2, 1, art.Size);
home.Place("poster", 74, 8, art.Size);
home.Place("rug", 34, 0, art.Size);
home.Place("bed", 2, 0, art.Size);
home.Place("lamp", 28, 0, art.Size);
home.Place("bookshelf", 60, 0, art.Size);
home.Place("beanbag", 37, 0, art.Size);
home.Place("plant", 82, 0, art.Size);

// The room, painted once at 1× and scaled up crisp.
var pixels = new uint[RW * RH];
art.PaintRoom(home, pixels, night: false);
using var room = Art.ToBitmap(pixels, RW, RH, S);

var clawd = new Clawd { Scale = S };
var painter = new ClawdPainter(ClawdArt.Load());
var platforms = new List<Platform> { new(0, RW * S, HomeCatalogue.FloorLine * S, 0) };
var id = -1;
foreach (var (l, r, y) in home.Surfaces(art.Size)) platforms.Add(new Platform(l * S, r * S, y * S, id--));
clawd.EnterRoom(new Rectangle(0, 0, RW * S, RH * S), platforms, 46 * S, 10 * S);

(double X, double Y) Spot(string move) => home.SpotFor(move, art.Size) is { } s ? (s.X * S, s.Y * S) : (RW * S / 2.0, HomeCatalogue.FloorLine * S);
void Go(string move, double now, string variant = Variants.Normal)
{
    var (x, y) = Spot(move);
    clawd.PopTo(x, y - 2 * S);
    clawd.Perform(move, variant, now);
}

var timeline = new List<(double At, Action<double> Do)>
{
    (0.3, now => clawd.Perform(Moves.Look, Variants.Normal, now)),
    (1.6, now => Go(Moves.Read, now)),
    (5.8, now => Go(Moves.Music, now)),
    (9.8, now => Go(Moves.Sleep, now)),
};
const double Warmup = 1.5, End = 14;

using var frame = new Bitmap(W, H, PixelFormat.Format32bppPArgb);
using var g = Graphics.FromImage(frame);
g.InterpolationMode = InterpolationMode.NearestNeighbor;
g.PixelOffsetMode = PixelOffsetMode.Half;
var pal = Art.Palette;
Color C(char c) => Color.FromArgb((int)pal[c]);

void Box()
{
    // The drawer's wooden frame: dark edge, wood, a light inner lip.
    g.Clear(C('t'));
    using (var wood = new SolidBrush(C('T'))) g.FillRectangle(wood, S, S, W - 2 * S, H - 2 * S);
    using (var lip = new SolidBrush(C('u'))) g.FillRectangle(lip, 2 * S, 2 * S, W - 4 * S, H - 4 * S);
    g.DrawImageUnscaled(room, Board * S, Board * S);
    using var shade = new SolidBrush(Color.FromArgb(70, 0, 0, 0));
    g.FillRectangle(shade, Board * S, Board * S, RW * S, S); // a soft shadow under the top board
}

double now = 0;
var dt = 1.0 / (Fps * Steps);
var away = new Point(-1000, -1000);
for (; now < Warmup; now += dt) clawd.Update(dt, now, away);
var next = 0;
var frameNo = 0;
while (now < Warmup + End)
{
    for (var s = 0; s < Steps; s++)
    {
        while (next < timeline.Count && timeline[next].At <= now - Warmup) timeline[next++].Do(now);
        clawd.Update(dt, now, away);
        now += dt;
    }
    Box();
    var clip = g.Save();
    g.SetClip(new Rectangle(Board * S, Board * S, RW * S, RH * S));
    painter.Paint(g, clawd, -Board * S, -Board * S);
    g.Restore(clip);
    frame.Save(Path.Combine(framesDir, $"f{frameNo++:0000}.png"), ImageFormat.Png);
}
Console.WriteLine($"{frameNo} frames -> {framesDir}");

var gif = Path.Combine("docs", "drawer.gif");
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
