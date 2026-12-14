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

    /// <summary>Raw text of an embedded art file, e.g. <c>sprites.clawd.txt</c>.</summary>
    public static string Text(string relative) => ReadText(relative);

    /// <summary>A bitmap from raw ARGB pixels, scaled up by a whole number with crisp edges.</summary>
    public static Bitmap ToBitmap(uint[] argb, int width, int height, int scale)
    {
        var bmp = new Bitmap(width * scale, height * scale, PixelFormat.Format32bppArgb);
        for (var y = 0; y < height * scale; y++)
            for (var x = 0; x < width * scale; x++)
                bmp.SetPixel(x, y, Color.FromArgb(unchecked((int)argb[y / scale * width + x / scale])));
        return bmp;
    }

    /// <summary>
    /// The app icon at <paramref name="size"/> px: picks whichever icon sprite fills the square best
    /// at a whole-number scale (the 16 px drawing for 16/32/48, the 10 px one for 20/24/40).
    /// </summary>
    public static Bitmap AppIcon(int size)
    {
        static int FilledPixels(PixelSprite s, int size)
        {
            var side = Math.Max(s.Width, s.Height);
            var scaled = Math.Max(1, size / side) * side;
            return scaled <= size ? scaled : 0;
        }

        var best = new[] { Sprite("icon"), Sprite("icon-small") }.MaxBy(s => FilledPixels(s, size))!;
        return ToIconBitmap(best, size);
    }

    /// <summary>
    /// A square icon bitmap: the sprite scaled by a whole number and centred, so every sprite pixel
    /// becomes an equal block (stretching 16 px to 20 or 24 px would double some columns and not others).
    /// </summary>
    public static Bitmap ToIconBitmap(PixelSprite sprite, int size)
    {
        var scale = Math.Max(1, size / Math.Max(sprite.Width, sprite.Height));
        int w = sprite.Width * scale, h = sprite.Height * scale;
        using var scaled = ToBitmap(sprite, w, h);
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            g.DrawImageUnscaled(scaled, (size - w) / 2, (size - h) / 2);
        }
        return bmp;
    }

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
