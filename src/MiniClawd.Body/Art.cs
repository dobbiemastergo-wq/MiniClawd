using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;

namespace MiniClawd.Body;

/// <summary>Loads the sprite grids from <c>art/</c> (embedded into this assembly) and turns them into bitmaps.</summary>
public static class Art
{
    private static readonly Assembly Self = typeof(Art).Assembly;
    private static readonly Lazy<Palette> LazyPalette = new(() => Palette.Parse(ReadText("palette.txt")));

    public static Palette Palette => LazyPalette.Value;

    public static PixelSprite Sprite(string name) => PixelSprite.Parse(ReadText($"sprites.{name}.txt"), Palette);

    /// <summary>Nearest-neighbour scale to exactly <paramref name="width"/>×<paramref name="height"/>, crisp pixels.</summary>
    public static Bitmap ToBitmap(PixelSprite sprite, int width, int height)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new int[width];
            for (var y = 0; y < height; y++)
            {
                var sy = y * sprite.Height / height;
                for (var x = 0; x < width; x++)
                    row[x] = unchecked((int)sprite[x * sprite.Width / width, sy]);
                System.Runtime.InteropServices.Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, width);
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        return bmp;
    }

    // RecursiveDir puts a path separator into resource names; normalise to dots once.
    private static readonly Lazy<Dictionary<string, string>> ResourceNames = new(() =>
        Self.GetManifestResourceNames().ToDictionary(n => n.Replace('\\', '.').Replace('/', '.'), StringComparer.OrdinalIgnoreCase));

    private static string ReadText(string relative)
    {
        var name = $"MiniClawd.Art.{relative}";
        using var stream = (ResourceNames.Value.TryGetValue(name, out var actual) ? Self.GetManifestResourceStream(actual) : null)
            ?? throw new FileNotFoundException($"Embedded art '{name}' not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
