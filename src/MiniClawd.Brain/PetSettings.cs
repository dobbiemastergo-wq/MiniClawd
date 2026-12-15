using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiniClawd.Brain;

/// <summary>Groups of things he notices, each switched on and off as a whole in the settings.</summary>
public enum Sense
{
    MouseAndKeyboard, WindowsAndApps, Sound, MicAndCamera, Clipboard, Files, LoadAndHeat, Network, Devices, SystemAndTime,
}

/// <summary>
/// Everything you can set, saved as <c>%APPDATA%\MiniClawd\settings.json</c>. Pure: no Windows calls, so the
/// rules (quiet hours, clamping, reading old or broken files) are tested.
/// </summary>
public sealed record PetSettings
{
    public const int MinSize = 2, MaxSize = 5, MinOpacity = 30, MaxLiveliness = 4;

    /// <summary>Sprite pixels are drawn this many screen pixels wide at 100% scaling: 2 small … 5 huge.</summary>
    public int Size { get; init; } = 3;

    /// <summary>30–100 %.</summary>
    public int Opacity { get; init; } = 100;

    /// <summary>The screen he lives on (its device name), or null for all of them.</summary>
    public string? Screen { get; init; }

    /// <summary>0 chill … 2 normal … 4 lively.</summary>
    public int Liveliness { get; init; } = 2;

    /// <summary>Senses that are switched off.</summary>
    public IReadOnlyList<Sense> Off { get; init; } = [];

    public bool QuietHours { get; init; }
    public int QuietFrom { get; init; } = 22;
    public int QuietTo { get; init; } = 7;

    /// <summary>Other Claude Code sessions walk along as little buddies.</summary>
    public bool ShowBuddies { get; init; } = true;

    /// <summary>Subagents follow him as tiny clones.</summary>
    public bool ShowClones { get; init; } = true;

    /// <summary>He wears the hat of the model Claude Code uses.</summary>
    public bool ShowHats { get; init; } = true;

    /// <summary>His drawer at the right screen edge.</summary>
    public bool Drawer { get; init; } = true;

    public bool On(Sense sense) => !Off.Contains(sense);

    public PetSettings With(Sense sense, bool on) =>
        this with { Off = on ? [.. Off.Where(s => s != sense)] : [.. Off.Where(s => s != sense).Append(sense)] };

    /// <summary>Whether quiet hours are on at this hour (the span may run past midnight: 22 → 7).</summary>
    public bool IsQuiet(int hour)
    {
        if (!QuietHours || QuietFrom == QuietTo) return false;
        return QuietFrom < QuietTo ? hour >= QuietFrom && hour < QuietTo : hour >= QuietFrom || hour < QuietTo;
    }

    /// <summary>Values out of range pulled back in, duplicates dropped.</summary>
    public PetSettings Clamped() => this with
    {
        Size = Math.Clamp(Size, MinSize, MaxSize),
        Opacity = Math.Clamp(Opacity, MinOpacity, 100),
        Liveliness = Math.Clamp(Liveliness, 0, MaxLiveliness),
        QuietFrom = Math.Clamp(QuietFrom, 0, 23),
        QuietTo = Math.Clamp(QuietTo, 0, 23),
        Off = [.. (Off ?? []).Where(Enum.IsDefined).Distinct()],
        Screen = string.IsNullOrWhiteSpace(Screen) ? null : Screen,
    };

    // ---- Saving ----

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Reads saved settings; anything missing keeps its default, a broken file gives the defaults.</summary>
    public static PetSettings FromJson(string json)
    {
        try
        {
            return (JsonSerializer.Deserialize<PetSettings>(json, Json) ?? new PetSettings()).Clamped();
        }
        catch (JsonException)
        {
            return new PetSettings();
        }
    }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MiniClawd", "settings.json");

    public static PetSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            return File.Exists(path) ? FromJson(File.ReadAllText(path)) : new PetSettings();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new PetSettings();
        }
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, ToJson());
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
