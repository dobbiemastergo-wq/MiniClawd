// Renders sprite previews to PNG and rebuilds art/MiniClawd.ico (the .exe icon).
// Usage (from the repo root):  dotnet run tools/RenderArt.cs -- <preview-folder>
#:property TargetFramework=net10.0-windows
#:property UseWindowsForms=true
#:property PublishAot=false
#:project ../src/MiniClawd.Body/MiniClawd.Body.csproj

using System.Drawing.Imaging;
using MiniClawd.Body;

var outDir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "MiniClawdArt");
Directory.CreateDirectory(outDir);
const int scale = 12;

// Single-grid sprites (the icons).
foreach (var file in Directory.GetFiles(Path.Combine("art", "sprites"), "icon*.txt"))
{
    var name = Path.GetFileNameWithoutExtension(file);
    var sprite = PixelSprite.Parse(File.ReadAllText(file), Art.Palette);
    using var bmp = Art.ToBitmap(sprite, sprite.Width * scale, sprite.Height * scale);
    bmp.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
}

// Clawd poses from the part sheet, side by side.
var clawd = ClawdArt.Parse(File.ReadAllText(Path.Combine("art", "sprites", "clawd.txt")), Art.Palette);
ClawdLook[] poses =
[
    new(), new(Eyes: EyeStyle.Blink), new(LookX: -1), new(LookX: 1, LookY: -1),
    new(Legs: LegPose.Walk1), new(Legs: LegPose.Walk2),
    new(ArmPose.Up, LegPose.Dangle1, EyeStyle.Wide), new(ArmPose.Up, LegPose.Dangle2, EyeStyle.Wide),
    new(ArmPose.Down, LegPose.Tuck), new(ArmPose.Down, LegPose.Tuck, EyeStyle.Closed), new(Legs: LegPose.Splay),
];
var buffer = new uint[clawd.Width * clawd.Height];
using (var sheet = new Bitmap(poses.Length * (clawd.Width + 2) * scale, clawd.Height * scale))
using (var g = Graphics.FromImage(sheet))
{
    g.Clear(Color.FromArgb(40, 40, 40));
    for (var i = 0; i < poses.Length; i++)
    {
        clawd.Compose(poses[i], buffer);
        using var frame = Art.ToBitmap(buffer, clawd.Width, clawd.Height, scale);
        g.DrawImageUnscaled(frame, i * (clawd.Width + 2) * scale, 0);
    }
    sheet.Save(Path.Combine(outDir, "clawd-poses.png"), ImageFormat.Png);
}
Console.WriteLine($"previews -> {outDir}");

// .ico with PNG-compressed entries (supported since Windows Vista).
int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
var images = sizes.Select(s =>
{
    using var bmp = Art.AppIcon(s);
    using var ms = new MemoryStream();
    bmp.Save(ms, ImageFormat.Png);
    return ms.ToArray();
}).ToArray();

using (var ico = new BinaryWriter(File.Create(Path.Combine("art", "MiniClawd.ico"))))
{
    ico.Write((ushort)0); ico.Write((ushort)1); ico.Write((ushort)sizes.Length);
    var offset = 6 + 16 * sizes.Length;
    for (var i = 0; i < sizes.Length; i++)
    {
        ico.Write((byte)(sizes[i] % 256)); ico.Write((byte)(sizes[i] % 256)); // 0 means 256
        ico.Write((byte)0); ico.Write((byte)0);
        ico.Write((ushort)1); ico.Write((ushort)32);
        ico.Write(images[i].Length); ico.Write(offset);
        offset += images[i].Length;
    }
    foreach (var img in images) ico.Write(img);
}
Console.WriteLine("art/MiniClawd.ico rebuilt");
