using System.Text.Json;
using System.Text.Json.Serialization;
using MiniClawd.Brain;

namespace MiniClawd.Body;

public enum ItemLayer { Wall, Floor, Rug }

/// <summary>
/// A piece of furniture he can have in his drawer. <see cref="Surface"/> is the row (from the item's top) he can
/// stand or sit on, if any; <see cref="Uses"/> are the moves he likes to do at it.
/// </summary>
public sealed record Furniture(string Id, string Name, ItemLayer Layer, int? Surface = null, params string[] Uses);

public sealed record Wallpaper(string Id, string Name, uint Base, uint Pattern, string Kind);

public sealed record Flooring(string Id, string Name, uint Base, uint Pattern, string Kind);

/// <summary>Everything that can go into his drawer. All of it is unlocked from the start.</summary>
public static class HomeCatalogue
{
    /// <summary>The room inside the drawer, in sprite pixels: the wall above, the floor below, his feet on the line.</summary>
    public const int RoomWidth = 96, RoomHeight = 46, WallHeight = 32, FloorLine = 40, RugLine = 42;

    public static readonly IReadOnlyList<Furniture> Furniture =
    [
        new("bed", "Bed", ItemLayer.Floor, 4, Moves.Sleep),
        new("beanbag", "Beanbag", ItemLayer.Floor, 2, Moves.Music, Moves.Sit),
        new("bookshelf", "Bookshelf", ItemLayer.Floor, null, Moves.Read),
        new("desk", "Desk", ItemLayer.Floor, 5, Moves.Laptop),
        new("tv", "TV", ItemLayer.Floor, null, Moves.Game),
        new("aquarium", "Aquarium", ItemLayer.Floor, 0, Moves.Look, Moves.Curious),
        new("lamp", "Lamp", ItemLayer.Floor),
        new("plant", "Plant", ItemLayer.Floor),
        new("rug", "Rug", ItemLayer.Rug),
        new("window", "Window", ItemLayer.Wall),
        new("poster", "Poster", ItemLayer.Wall),
        new("picture", "Picture", ItemLayer.Wall),
        new("clock", "Clock", ItemLayer.Wall),
        new("lights", "String lights", ItemLayer.Wall),
    ];

    public static readonly IReadOnlyList<Wallpaper> Wallpapers =
    [
        new("cream", "Cream", 0xFFF3E9D8, 0xFFE9DCC6, "plain"),
        new("blue", "Blue stripes", 0xFFC9DCEC, 0xFFB3CCE2, "stripes"),
        new("pink", "Pink dots", 0xFFF7DDE4, 0xFFEBB9C6, "dots"),
        new("mint", "Mint checks", 0xFFD3EEDD, 0xFFBEE3CC, "checks"),
        new("panels", "Wood panels", 0xFFC9A274, 0xFFB78F61, "panels"),
        new("night", "Starry night", 0xFF2E3557, 0xFFFFD84A, "stars"),
    ];

    public static readonly IReadOnlyList<Flooring> Floors =
    [
        new("planks", "Wooden planks", 0xFFA0703F, 0xFF87592F, "planks"),
        new("tiles", "Tiles", 0xFFEAE5DB, 0xFFCFC7B8, "checks"),
        new("carpet", "Carpet", 0xFF7F9C6E, 0xFF718E61, "speckles"),
        new("stone", "Stone", 0xFFA3ADB8, 0xFF8E99A5, "stones"),
        new("grass", "Grass", 0xFF7BC46B, 0xFF67AE58, "grass"),
    ];

    public static Furniture? Item(string id) => Furniture.FirstOrDefault(f => f.Id == id);
}

/// <summary>A piece of furniture in his drawer: where its top-left is (room pixels) and whether it's flipped.</summary>
public sealed record Placed(string Id, int X, int Y, bool Flip = false);

/// <summary>
/// His drawer: wallpaper, floor, what's where, and whether he's in it. Pure; sizes of the items come from their
/// art. Saved as a small JSON file.
/// </summary>
public sealed class HomeLayout
{
    public string Wallpaper { get; set; } = "cream";
    public string Floor { get; set; } = "planks";
    public List<Placed> Items { get; set; } = [];

    /// <summary>He was in his drawer when the app last closed.</summary>
    public bool Inside { get; set; }

    /// <summary>A cosy start: a bed, a rug, a plant, a lamp and a window.</summary>
    public static HomeLayout Starter(Func<string, (int W, int H)> size)
    {
        var home = new HomeLayout();
        home.Place("window", 38, 6, size);
        home.Place("rug", 44, 0, size);
        home.Place("bed", 4, 0, size);
        home.Place("lamp", 32, 0, size);
        home.Place("plant", 82, 0, size);
        return home;
    }

    /// <summary>Puts an item at x (and y, for wall items), kept inside the room. Returns its index.</summary>
    public int Place(string id, int x, int y, Func<string, (int W, int H)> size, bool flip = false)
    {
        var item = HomeCatalogue.Item(id) ?? throw new ArgumentException($"No furniture called '{id}'.", nameof(id));
        Items.Add(Fit(new Placed(id, x, y, flip), item, size));
        return Items.Count - 1;
    }

    public void Move(int index, int x, int y, Func<string, (int W, int H)> size)
    {
        var p = Items[index];
        Items[index] = Fit(p with { X = x, Y = y }, HomeCatalogue.Item(p.Id)!, size);
    }

    public void Flip(int index) => Items[index] = Items[index] with { Flip = !Items[index].Flip };

    public void Remove(int index) => Items.RemoveAt(index);

    /// <summary>Floor items stand on the floor line, rugs lie under him, wall items stay on the wall.</summary>
    public static Placed Fit(Placed p, Furniture item, Func<string, (int W, int H)> size)
    {
        var (w, h) = size(p.Id);
        var x = Math.Clamp(p.X, 0, Math.Max(0, HomeCatalogue.RoomWidth - w));
        var y = item.Layer switch
        {
            ItemLayer.Floor => HomeCatalogue.FloorLine - h,
            ItemLayer.Rug => HomeCatalogue.RugLine - h,
            _ => Math.Clamp(p.Y, 1, Math.Max(1, HomeCatalogue.WallHeight - 2 - h)),
        };
        return p with { X = x, Y = y };
    }

    /// <summary>Where he'd go to do <paramref name="move"/>: the middle of the first item for it, on top if he can be.</summary>
    public (double X, double Y)? SpotFor(string move, Func<string, (int W, int H)> size)
    {
        foreach (var p in Items)
        {
            if (HomeCatalogue.Item(p.Id) is not { } item || !item.Uses.Contains(move)) continue;
            var (w, _) = size(p.Id);
            return (p.X + w / 2.0, item.Surface is { } top ? p.Y + top : HomeCatalogue.FloorLine);
        }
        return null;
    }

    /// <summary>The tops he can stand on: (left, right, y) in room pixels.</summary>
    public IEnumerable<(int Left, int Right, int Y)> Surfaces(Func<string, (int W, int H)> size)
    {
        foreach (var p in Items)
            if (HomeCatalogue.Item(p.Id) is { Surface: { } top })
            {
                var (w, _) = size(p.Id);
                yield return (p.X + 1, p.X + w - 1, p.Y + top);
            }
    }

    // ---- Saving ----

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Reads a saved drawer; unknown furniture and colours are dropped, so old files keep working.</summary>
    public static HomeLayout? FromJson(string json, Func<string, (int W, int H)> size)
    {
        HomeLayout? home;
        try
        {
            home = JsonSerializer.Deserialize<HomeLayout>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
        if (home is null) return null;
        if (HomeCatalogue.Wallpapers.All(w => w.Id != home.Wallpaper)) home.Wallpaper = "cream";
        if (HomeCatalogue.Floors.All(f => f.Id != home.Floor)) home.Floor = "planks";
        home.Items = [.. (home.Items ?? []).Where(p => p is not null && HomeCatalogue.Item(p.Id) is not null)
            .Select(p => Fit(p, HomeCatalogue.Item(p.Id)!, size))];
        return home;
    }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MiniClawd", "home.json");

    public static HomeLayout Load(Func<string, (int W, int H)> size)
    {
        try
        {
            if (File.Exists(DefaultPath) && FromJson(File.ReadAllText(DefaultPath), size) is { } home) return home;
        }
        catch (IOException)
        {
        }
        return Starter(size);
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DefaultPath)!);
            var temp = DefaultPath + ".tmp";
            File.WriteAllText(temp, ToJson());
            File.Move(temp, DefaultPath, overwrite: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
