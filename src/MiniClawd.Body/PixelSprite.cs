using System.Globalization;

namespace MiniClawd.Body;

/// <summary>
/// A sprite drawn as a text grid: one character is one pixel, looked up in a <see cref="Palette"/>.
/// Pixels are stored as premultiplied-free ARGB (0 = transparent).
/// </summary>
public sealed class PixelSprite
{
    public int Width { get; }
    public int Height { get; }
    private readonly uint[] _argb;

    private PixelSprite(int width, int height, uint[] argb)
    {
        Width = width;
        Height = height;
        _argb = argb;
    }

    public uint this[int x, int y] => _argb[y * Width + x];

    public static PixelSprite Parse(string grid, Palette palette)
    {
        var rows = grid.Replace("\r", "")
            .Split('\n')
            .Where(r => r.Length > 0 && !r.StartsWith('#'))
            .ToArray();
        if (rows.Length == 0) throw new FormatException("Sprite grid is empty.");

        var width = rows[0].Length;
        var pixels = new uint[width * rows.Length];
        for (var y = 0; y < rows.Length; y++)
        {
            if (rows[y].Length != width)
                throw new FormatException($"Row {y} is {rows[y].Length} wide, expected {width}.");
            for (var x = 0; x < width; x++)
                pixels[y * width + x] = palette[rows[y][x]];
        }
        return new PixelSprite(width, rows.Length, pixels);
    }
}

/// <summary>Maps grid characters to colours. "." is always transparent.</summary>
public sealed class Palette
{
    private readonly Dictionary<char, uint> _colours = new() { ['.'] = 0 };

    public uint this[char c] =>
        _colours.TryGetValue(c, out var argb) ? argb : throw new FormatException($"Colour '{c}' is not in the palette.");

    /// <summary>Lines of <c>&lt;char&gt; &lt;RRGGBB|AARRGGBB&gt; [name]</c>; <c>#</c> starts a comment.</summary>
    public static Palette Parse(string text)
    {
        var palette = new Palette();
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts[0].Length != 1)
                throw new FormatException($"Bad palette line: '{line}'.");
            var hex = parts[1];
            var argb = uint.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            if (hex.Length == 6) argb |= 0xFF000000;
            else if (hex.Length != 8) throw new FormatException($"Bad colour '{hex}'.");
            palette._colours[parts[0][0]] = argb;
        }
        return palette;
    }
}
