namespace MiniClawd.Brain;

/// <summary>
/// Something that happened: a sensor reading, a Claude Code step, a poke from the debug menu.
/// <paramref name="Type"/> is a dotted name such as <c>window.maximized</c> or <c>claude.done</c>.
/// </summary>
public sealed record PetEvent(string Type, DateTimeOffset Time, IReadOnlyDictionary<string, string>? Data = null)
{
    public static PetEvent Now(string type, IReadOnlyDictionary<string, string>? data = null) =>
        new(type, DateTimeOffset.Now, data);
}
