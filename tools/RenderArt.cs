// Renders every sprite in art/ to PNG previews and rebuilds art/MiniClawd.ico (the .exe icon).
// Usage (from the repo root):  dotnet run tools/RenderArt.cs -- <preview-folder>
#:property TargetFramework=net10.0-windows
#:property UseWindowsForms=true
#:property PublishAot=false
#:project ../src/MiniClawd.Body/MiniClawd.Body.csproj

using System.Drawing.Imaging;
using MiniClawd.Body;

var outDir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "MiniClawdArt");
Directory.CreateDirectory(outDir);

var spriteDir = Path.Combine("art", "sprites");
foreach (var file in Directory.GetFiles(spriteDir, "*.txt"))
{
    var name = Path.GetFileNameWithoutExtension(file);
    var sprite = PixelSprite.Parse(File.ReadAllText(file), Art.Palette);
    const int scale = 16;
    using var bmp = Art.ToBitmap(sprite, sprite.Width * scale, sprite.Height * scale);
    var png = Path.Combine(outDir, name + ".png");
    bmp.Save(png, ImageFormat.Png);
    Console.WriteLine($"{name}: {sprite.Width}x{sprite.Height} -> {png}");
}

// .ico with PNG-compressed entries (supported since Windows Vista).
var icon = PixelSprite.Parse(File.ReadAllText(Path.Combine(spriteDir, "icon.txt")), Art.Palette);
int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
var images = sizes.Select(s =>
{
    using var bmp = Art.ToIconBitmap(icon, s);
    using var ms = new MemoryStream();
    bmp.Save(ms, ImageFormat.Png);
    bmp.Save(Path.Combine(outDir, $"icon-{s}.png"), ImageFormat.Png);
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
