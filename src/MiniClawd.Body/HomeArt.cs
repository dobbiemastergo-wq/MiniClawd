namespace MiniClawd.Body;

/// <summary>A small picture: ARGB pixels, 0 = transparent.</summary>
public sealed record PixelImage(int Width, int Height, uint[] Pixels)
{
    public uint this[int x, int y] => Pixels[y * Width + x];
}

/// <summary>
/// The furniture art (art/sprites/home.txt) and the painting of his room: wallpaper, floor and furniture into a
/// 1× pixel buffer, which the drawer scales up. Pure, apart from reading the embedded art.
/// </summary>
public sealed class HomeArt
{
    private readonly Dictionary<string, PixelImage> _items;

    private HomeArt(Dictionary<string, PixelImage> items) => _items = items;

    private static readonly Lazy<HomeArt> Default = new(() => Parse(Art.Text("sprites.home.txt"), Art.Palette));

    public static HomeArt Load() => Default.Value;

    public IReadOnlyCollection<string> Names => _items.Keys;

    public PixelImage this[string id] => _items[id];

    /// <summary>An item's size in sprite pixels (0×0 for one without art).</summary>
    public (int W, int H) Size(string id) => _items.TryGetValue(id, out var i) ? (i.Width, i.Height) : (0, 0);

    /// <summary>"@id" blocks of rows; rows may differ in width (shorter ones are padded with transparency).</summary>
    public static HomeArt Parse(string text, Palette palette)
    {
        var items = new Dictionary<string, PixelImage>();
        string? name = null;
        var rows = new List<string>();

        void Flush()
        {
            if (name is null) return;
            if (rows.Count == 0) throw new FormatException($"Furniture '{name}' has no pixels.");
            var w = rows.Max(r => r.Length);
            var pixels = new uint[w * rows.Count];
            for (var y = 0; y < rows.Count; y++)
                for (var x = 0; x < rows[y].Length; x++)
                    pixels[y * w + x] = palette[rows[y][x]];
            items[name] = new PixelImage(w, rows.Count, pixels);
            rows.Clear();
        }

        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith('@'))
            {
                Flush();
                name = line[1..].Trim();
            }
            else
            {
                if (name is null) throw new FormatException("Pixel row before the first @item.");
                rows.Add(line);
            }
        }
        Flush();
        return new HomeArt(items);
    }

    /// <summary>Paints the whole room (RoomWidth × RoomHeight) into <paramref name="room"/>.</summary>
    public void PaintRoom(HomeLayout home, uint[] room, bool night)
    {
        const int w = HomeCatalogue.RoomWidth, h = HomeCatalogue.RoomHeight, wall = HomeCatalogue.WallHeight;
        var paper = HomeCatalogue.Wallpapers.FirstOrDefault(p => p.Id == home.Wallpaper) ?? HomeCatalogue.Wallpapers[0];
        var floor = HomeCatalogue.Floors.FirstOrDefault(f => f.Id == home.Floor) ?? HomeCatalogue.Floors[0];

        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                room[y * w + x] = y < wall ? WallpaperAt(paper, x, y) : FloorAt(floor, x, y - wall);
        // A skirting board, and a soft shadow where the wall meets the floor.
        for (var x = 0; x < w; x++)
        {
            room[(wall - 1) * w + x] = 0xFF8B5A2B;
            room[wall * w + x] = Darken(room[wall * w + x], 0.82);
        }

        foreach (var layer in new[] { ItemLayer.Wall, ItemLayer.Rug, ItemLayer.Floor })
            foreach (var p in home.Items)
                if (HomeCatalogue.Item(p.Id) is { } item && item.Layer == layer && _items.TryGetValue(p.Id, out var art))
                    Blit(Night(art, p.Id, night), room, w, h, p.X, p.Y, p.Flip);
    }

    /// <summary>At night the window shows a dark sky.</summary>
    private static PixelImage Night(PixelImage art, string id, bool night)
    {
        if (!night || id != "window") return art;
        var sky = Art.Palette['a'];
        var cloud = Art.Palette['W'];
        var pixels = art.Pixels.Select(c => c == sky ? 0xFF1F2747u : c == cloud ? 0xFF3A4570u : c).ToArray();
        return art with { Pixels = pixels };
    }

    /// <summary>Copies an image into a buffer at (x, y), optionally mirrored, skipping transparent pixels.</summary>
    public static void Blit(PixelImage art, uint[] target, int tw, int th, int x, int y, bool flip = false)
    {
        for (var row = 0; row < art.Height; row++)
        {
            var ty = y + row;
            if (ty < 0 || ty >= th) continue;
            for (var col = 0; col < art.Width; col++)
            {
                var c = art[flip ? art.Width - 1 - col : col, row];
                var tx = x + col;
                if (c == 0 || tx < 0 || tx >= tw) continue;
                target[ty * tw + tx] = c;
            }
        }
    }

    public static uint WallpaperAt(Wallpaper p, int x, int y) => p.Kind switch
    {
        "stripes" => x % 6 < 3 ? p.Base : p.Pattern,
        "dots" => (x % 6 == 2 && y % 6 == 2) || (x % 6 == 5 && y % 6 == 5) ? p.Pattern : p.Base,
        "checks" => (x / 4 + y / 4) % 2 == 0 ? p.Base : p.Pattern,
        "panels" => x % 8 == 0 ? Darken(p.Pattern, 0.85) : x % 8 < 4 ? p.Base : p.Pattern,
        "stars" => Hash(x, y) % 89 == 0 ? p.Pattern : Hash(x, y) % 113 == 1 ? 0xFF8C93C8 : p.Base,
        _ => y % 8 == 7 ? p.Pattern : p.Base,
    };

    /// <summary>The floor, seen from above the front: rows nearer the front are a touch lighter.</summary>
    public static uint FloorAt(Flooring f, int x, int y)
    {
        var c = f.Kind switch
        {
            "planks" => y % 4 == 3 || (x + y / 4 * 11) % 23 == 0 ? f.Pattern : f.Base,
            "checks" => (x / 6 + y / 3) % 2 == 0 ? f.Base : f.Pattern,
            "speckles" => Hash(x, y) % 7 == 0 ? f.Pattern : f.Base,
            "stones" => (y % 5 == 4 || (x + (y / 5) * 6) % 12 == 0) ? f.Pattern : f.Base,
            "grass" => Hash(x, y) % 5 == 0 ? f.Pattern : Hash(x, y) % 41 == 3 ? 0xFFFFD84A : f.Base,
            _ => f.Base,
        };
        return Lighten(c, y * 0.012);
    }

    private static int Hash(int x, int y) => (int)((uint)(x * 73856093 ^ y * 19349663) % 1000003);

    public static uint Darken(uint c, double f) =>
        (c & 0xFF000000) | (uint)((int)(((c >> 16) & 0xFF) * f) << 16) | (uint)((int)(((c >> 8) & 0xFF) * f) << 8) | (uint)(int)((c & 0xFF) * f);

    public static uint Lighten(uint c, double f)
    {
        uint Channel(uint v) => (uint)Math.Min(255, v + (255 - v) * f);
        return (c & 0xFF000000) | Channel((c >> 16) & 0xFF) << 16 | Channel((c >> 8) & 0xFF) << 8 | Channel(c & 0xFF);
    }
}
