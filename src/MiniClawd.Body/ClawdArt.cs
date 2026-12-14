namespace MiniClawd.Body;

public enum ArmPose { Out, Up, Down }

public enum LegPose { Stand, Walk1, Walk2, Dangle1, Dangle2, Tuck, Splay }

public enum EyeStyle { Open, Blink, Closed, Wide }

/// <summary>One frame of Clawd: which parts to show and where his eyes look.</summary>
public readonly record struct ClawdLook(
    ArmPose Arms = ArmPose.Out,
    LegPose Legs = LegPose.Stand,
    EyeStyle Eyes = EyeStyle.Open,
    int LookX = 0,
    int LookY = 0);

/// <summary>
/// The Clawd part sheet (<c>art/sprites/clawd.txt</c>) and the code that layers parts into a frame.
/// Eyes are drawn here rather than in the sheet so they can move independently of every pose.
/// </summary>
public sealed class ClawdArt
{
    // Eye columns and rows on the canvas (see clawd.txt: body spans columns 3-18, rows 3-12).
    private const int LeftEyeX = 6, RightEyeX = 15, EyeTop = 6;

    private readonly Dictionary<string, (int X, int Y, uint Argb)[]> _parts;
    private readonly uint _eyeColour;

    public int Width { get; }
    public int Height { get; }

    /// <summary>Where his feet touch the ground, in canvas pixels (bottom centre of the standing legs).</summary>
    public static (double X, double Y) Feet(LegPose legs) =>
        (11, legs is LegPose.Tuck or LegPose.Splay ? 14 : 16);

    private ClawdArt(int width, int height, Dictionary<string, (int, int, uint)[]> parts, uint eyeColour)
    {
        Width = width;
        Height = height;
        _parts = parts;
        _eyeColour = eyeColour;
    }

    private static readonly Lazy<ClawdArt> Default = new(() => Parse(Art.Text("sprites.clawd.txt"), Art.Palette));

    public static ClawdArt Load() => Default.Value;

    public IReadOnlyCollection<string> PartNames => _parts.Keys;

    public static ClawdArt Parse(string text, Palette palette)
    {
        int width = 0, height = 0;
        var parts = new Dictionary<string, (int, int, uint)[]>();
        string? name = null;
        var row = 0;
        var pixels = new List<(int, int, uint)>();

        void Flush()
        {
            if (name is not null) parts[name] = [.. pixels];
            pixels.Clear();
        }

        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0 || line.StartsWith('#')) continue;

            if (line.StartsWith("size "))
            {
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                width = int.Parse(p[1]);
                height = int.Parse(p[2]);
            }
            else if (line.StartsWith('@'))
            {
                Flush();
                var p = line[1..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                name = p[0];
                row = int.Parse(p[1]);
            }
            else
            {
                if (name is null) throw new FormatException("Pixel row before the first @part.");
                if (width == 0) throw new FormatException("Missing 'size W H' line.");
                if (line.Length != width) throw new FormatException($"Part '{name}' row {row} is {line.Length} wide, expected {width}.");
                if (row >= height) throw new FormatException($"Part '{name}' runs past the canvas height {height}.");
                for (var x = 0; x < width; x++)
                {
                    var argb = palette[line[x]];
                    if (argb != 0) pixels.Add((x, row, argb));
                }
                row++;
            }
        }
        Flush();
        return new ClawdArt(width, height, parts, palette['k']);
    }

    /// <summary>Layers one frame into <paramref name="argb"/> (Width × Height, cleared first).</summary>
    public void Compose(ClawdLook look, uint[] argb)
    {
        Array.Clear(argb);
        Draw("body", argb);
        Draw(look.Arms switch { ArmPose.Up => "arms.up", ArmPose.Down => "arms.down", _ => "arms.out" }, argb);
        Draw(look.Legs switch
        {
            LegPose.Walk1 => "legs.walk1",
            LegPose.Walk2 => "legs.walk2",
            LegPose.Dangle1 => "legs.dangle1",
            LegPose.Dangle2 => "legs.dangle2",
            LegPose.Tuck => "legs.tuck",
            LegPose.Splay => "legs.splay",
            _ => "legs.stand",
        }, argb);

        var dx = Math.Clamp(look.LookX, -1, 1);
        var dy = Math.Clamp(look.LookY, -1, 0);
        foreach (var eyeX in (ReadOnlySpan<int>)[LeftEyeX, RightEyeX])
        {
            var x = eyeX + dx;
            var y = EyeTop + dy;
            switch (look.Eyes)
            {
                case EyeStyle.Open:
                    Dot(x, y, argb); Dot(x, y + 1, argb);
                    break;
                case EyeStyle.Blink:
                    Dot(x, y + 1, argb);
                    break;
                case EyeStyle.Closed:
                    // A flat line, widened towards the outside of the face so the pair stays symmetric.
                    Dot(eyeX, EyeTop + 1, argb); Dot(eyeX < 11 ? eyeX - 1 : eyeX + 1, EyeTop + 1, argb);
                    break;
                case EyeStyle.Wide:
                    Dot(x, y - 1, argb); Dot(x, y, argb); Dot(x, y + 1, argb);
                    break;
            }
        }
    }

    private void Draw(string part, uint[] argb)
    {
        foreach (var (x, y, c) in _parts[part]) argb[y * Width + x] = c;
    }

    private void Dot(int x, int y, uint[] argb)
    {
        if ((uint)x < Width && (uint)y < Height) argb[y * Width + x] = _eyeColour;
    }
}
