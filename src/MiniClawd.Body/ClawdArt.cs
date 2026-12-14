namespace MiniClawd.Body;

/// <summary>Out, Up, Down: both arms (front view). Reach, Type1, Type2, Lift: the front arm when he's turned.</summary>
public enum ArmPose { Out, Up, Down, Reach, Type1, Type2, Lift }

/// <summary>TurnStand and TurnSit are for when he's turned three-quarters.</summary>
public enum LegPose { Stand, Walk1, Walk2, Dangle1, Dangle2, Tuck, Splay, TurnStand, TurnSit }

public enum EyeStyle { Open, Blink, Closed, Wide, Happy, Dizzy }

/// <summary>Toys drawn in code because they move every frame.</summary>
public enum Toy { None, Juggle, Yoyo }

/// <summary>Where one swinging leg's tip is relative to its hip, in thirds of a sprite pixel.</summary>
public readonly record struct LegTip(sbyte X, sbyte Y);

/// <summary>The four leg tips (left to right) while his legs swing freely; see <see cref="Clawd"/>.</summary>
public readonly record struct LegTips(LegTip A, LegTip B, LegTip C, LegTip D)
{
    public LegTip this[int i] => i switch { 0 => A, 1 => B, 2 => C, _ => D };
}

/// <summary>
/// One frame of Clawd: which parts to show and where his eyes look.
/// <paramref name="RightArm"/> overrides the right arm (his left side on screen is <paramref name="Arms"/>).
/// <paramref name="Prop"/> is a part from <c>art/sprites/props.txt</c>; <paramref name="Anim"/> is the toy's frame.
/// <paramref name="Tips"/>, when set, draws free-swinging legs instead of <paramref name="Legs"/>.
/// <paramref name="Turned"/> draws him three-quarters to the left; <paramref name="Flip"/> mirrors the whole frame
/// (props too) so he faces right. <paramref name="PropDY"/> moves the prop down (ground props while he stands).
/// <paramref name="Extra"/> is a second prop drawn under <paramref name="Prop"/> (glasses, a plank);
/// <paramref name="Hat"/> is drawn on top of everything (his model look; a "<c>.turn</c>" version when turned).
/// </summary>
public readonly record struct ClawdLook(
    ArmPose Arms = ArmPose.Out,
    LegPose Legs = LegPose.Stand,
    EyeStyle Eyes = EyeStyle.Open,
    int LookX = 0,
    int LookY = 0,
    ArmPose? RightArm = null,
    string? Prop = null,
    Toy Toy = Toy.None,
    int Anim = 0,
    LegTips? Tips = null,
    bool Turned = false,
    bool Flip = false,
    int PropDY = 0,
    string? Extra = null,
    string? Hat = null);

/// <summary>
/// The Clawd part sheet (<c>art/sprites/clawd.txt</c>), his props (<c>art/sprites/props.txt</c>) and the code
/// that layers them into a frame. Eyes and toys are drawn here so they can move independently of every pose.
/// The frame is the sheet's canvas with room around it for props (<see cref="PadX"/>, <see cref="PadTop"/>,
/// <see cref="PadBottom"/>); sheet coordinates are shifted by that padding.
/// </summary>
public sealed class ClawdArt
{
    public const int PadX = 8, PadTop = 10, PadBottom = 2;

    // Eye columns and rows on the sheet (see clawd.txt: body spans columns 3-18, rows 3-12).
    private const int LeftEyeX = 6, RightEyeX = 15, EyeTop = 6, MiddleX = 11;
    private const int TurnedLeftEyeX = 6, TurnedRightEyeX = 12;

    public const int JuggleFrames = 48, YoyoFrames = 16;

    /// <summary>Hip columns of the four legs, and the row they hang from.</summary>
    public static readonly int[] HipColumns = [4, 7, 14, 17];
    public const int HipRow = 13;

    private readonly Dictionary<string, (int X, int Y, uint Argb)[]> _parts;
    private readonly Dictionary<string, (int X, int Y, uint Argb)[]> _props;
    private readonly uint _eyeColour, _string, _body;
    private readonly uint[] _balls;

    /// <summary>The sheet's own canvas size (without padding).</summary>
    public int SheetWidth { get; }
    public int SheetHeight { get; }

    /// <summary>The composed frame's size (sheet plus padding).</summary>
    public int Width => SheetWidth + 2 * PadX;
    public int Height => SheetHeight + PadTop + PadBottom;

    /// <summary>Where his feet touch the ground, in frame pixels (bottom centre of the standing legs).</summary>
    public static (double X, double Y) Feet(LegPose legs) =>
        (MiddleX + PadX, (legs is LegPose.Tuck or LegPose.Splay or LegPose.TurnSit ? 14 : 16) + PadTop);

    private ClawdArt(int width, int height, Dictionary<string, (int, int, uint)[]> parts,
        Dictionary<string, (int, int, uint)[]> props, Palette palette)
    {
        SheetWidth = width;
        SheetHeight = height;
        _parts = parts;
        _props = props;
        _eyeColour = palette['k'];
        _string = palette['W'];
        _body = palette['O'];
        _balls = [palette['y'], palette['b'], palette['p']];
    }

    private static readonly Lazy<ClawdArt> Default = new(() =>
        Parse(Art.Text("sprites.clawd.txt"), Art.Palette, Art.Text("sprites.props.txt")));

    public static ClawdArt Load() => Default.Value;

    public IReadOnlyCollection<string> PartNames => _parts.Keys;
    public IReadOnlyCollection<string> PropNames => _props.Keys;

    public static ClawdArt Parse(string text, Palette palette, string? propsText = null)
    {
        var (width, height, parts) = ParseSheet(text, palette, fullWidth: true, 0, 0);
        var props = propsText is null ? [] : ParseSheet(propsText, palette, fullWidth: false, width, height).Parts;
        return new ClawdArt(width, height, parts, props, palette);
    }

    /// <summary>
    /// Reads "@name row" parts (full canvas width) or "@name x y" props (any width, placed at x, y).
    /// </summary>
    private static (int Width, int Height, Dictionary<string, (int, int, uint)[]> Parts) ParseSheet(
        string text, Palette palette, bool fullWidth, int width, int height)
    {
        var parts = new Dictionary<string, (int, int, uint)[]>();
        string? name = null;
        int left = 0, row = 0;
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
                if (fullWidth)
                {
                    if (p.Length != 2) throw new FormatException($"Part '{name}' needs '@name row'.");
                    left = 0;
                    row = int.Parse(p[1]);
                }
                else
                {
                    if (p.Length != 3) throw new FormatException($"Prop '{name}' needs '@name x y'.");
                    left = int.Parse(p[1]);
                    row = int.Parse(p[2]);
                }
            }
            else
            {
                if (name is null) throw new FormatException("Pixel row before the first @part.");
                if (width == 0) throw new FormatException("Missing 'size W H' line.");
                if (fullWidth)
                {
                    if (line.Length != width) throw new FormatException($"Part '{name}' row {row} is {line.Length} wide, expected {width}.");
                    if (row >= height) throw new FormatException($"Part '{name}' runs past the canvas height {height}.");
                }
                else if (left < -PadX || left + line.Length > width + PadX || row < -PadTop || row >= height + PadBottom)
                {
                    throw new FormatException($"Prop '{name}' row {row} doesn't fit in the padded canvas.");
                }
                for (var x = 0; x < line.Length; x++)
                {
                    var argb = palette[line[x]];
                    if (argb != 0) pixels.Add((left + x, row, argb));
                }
                row++;
            }
        }
        Flush();
        return (width, height, parts);
    }

    /// <summary>Layers one frame into <paramref name="argb"/> (Width × Height, cleared first).</summary>
    public void Compose(ClawdLook look, uint[] argb)
    {
        Array.Clear(argb);
        if (look.Turned) ComposeTurned(look, argb);
        else ComposeFront(look, argb);

        if (look.Extra is { } extra && _props.TryGetValue(extra, out var under)) Draw(under, argb);
        if (look.Prop is { } prop && _props.TryGetValue(prop, out var pixels)) Draw(pixels, argb, dy: look.PropDY);
        switch (look.Toy)
        {
            case Toy.Juggle: DrawJuggling(look.Anim, argb); break;
            case Toy.Yoyo: DrawYoyo(look.Anim, argb); break;
        }
        if (look.Hat is { } hat &&
            (look.Turned && _props.TryGetValue(hat + ".turn", out var worn) || _props.TryGetValue(hat, out worn)))
            Draw(worn, argb);
        if (look.Flip) Mirror(argb);
    }

    private void ComposeFront(ClawdLook look, uint[] argb)
    {
        Draw(_parts["body"], argb);
        var arms = FrontArms(look.Arms);
        if (look.RightArm is { } right && FrontArms(right) != arms)
        {
            Draw(_parts[ArmPart(arms)], argb, x => x < MiddleX);
            Draw(_parts[ArmPart(FrontArms(right))], argb, x => x >= MiddleX);
        }
        else
        {
            Draw(_parts[ArmPart(arms)], argb);
        }
        if (look.Tips is { } tips) DrawSwingingLegs(tips, argb);
        else Draw(_parts[look.Legs switch
        {
            LegPose.Walk1 => "legs.walk1",
            LegPose.Walk2 => "legs.walk2",
            LegPose.Dangle1 => "legs.dangle1",
            LegPose.Dangle2 => "legs.dangle2",
            LegPose.Tuck or LegPose.TurnSit => "legs.tuck",
            LegPose.Splay => "legs.splay",
            _ => "legs.stand",
        }], argb);
        DrawEyes(look, argb, LeftEyeX, RightEyeX);
    }

    private void ComposeTurned(ClawdLook look, uint[] argb)
    {
        Draw(_parts["body.turn"], argb);
        Draw(_parts[look.Arms switch
        {
            ArmPose.Type1 => "arm.type1",
            ArmPose.Type2 => "arm.type2",
            ArmPose.Lift or ArmPose.Up => "arm.lift",
            _ => "arm.reach",
        }], argb);
        Draw(_parts[look.Legs is LegPose.TurnSit or LegPose.Tuck ? "legs.turn.sit" : "legs.turn"], argb);
        DrawEyes(look, argb, TurnedLeftEyeX, TurnedRightEyeX);
    }

    /// <summary>Front-arm poses only exist turned; facing you they read as arms out.</summary>
    private static ArmPose FrontArms(ArmPose pose) =>
        pose is ArmPose.Out or ArmPose.Up or ArmPose.Down ? pose : ArmPose.Out;

    private void Mirror(uint[] argb)
    {
        for (var y = 0; y < Height; y++) Array.Reverse(argb, y * Width, Width);
    }

    private static string ArmPart(ArmPose pose) => pose switch
    {
        ArmPose.Up => "arms.up",
        ArmPose.Down => "arms.down",
        _ => "arms.out",
    };

    private void DrawEyes(ClawdLook look, uint[] argb, int leftEyeX, int rightEyeX)
    {
        var dx = Math.Clamp(look.LookX, -1, 1);
        var dy = Math.Clamp(look.LookY, -1, 1);
        var middle = (leftEyeX + rightEyeX) / 2.0;
        foreach (var eyeX in (ReadOnlySpan<int>)[leftEyeX, rightEyeX])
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
                    Dot(eyeX, EyeTop + 1, argb); Dot(eyeX < middle ? eyeX - 1 : eyeX + 1, EyeTop + 1, argb);
                    break;
                case EyeStyle.Wide:
                    Dot(x, y - 1, argb); Dot(x, y, argb); Dot(x, y + 1, argb);
                    break;
                case EyeStyle.Happy: // ^
                    Dot(eyeX - 1, EyeTop + 1, argb); Dot(eyeX, EyeTop, argb); Dot(eyeX + 1, EyeTop + 1, argb);
                    break;
                case EyeStyle.Dizzy: // x
                    Dot(eyeX - 1, EyeTop - 1, argb); Dot(eyeX + 1, EyeTop - 1, argb); Dot(eyeX, EyeTop, argb);
                    Dot(eyeX - 1, EyeTop + 1, argb); Dot(eyeX + 1, EyeTop + 1, argb);
                    break;
            }
        }
    }

    /// <summary>Three balls in a cascade: up and over his head from hand to hand, then back low across.</summary>
    private void DrawJuggling(int frame, uint[] argb)
    {
        for (var i = 0; i < 3; i++)
        {
            var p = ((frame + i * JuggleFrames / 3) % JuggleFrames) / (double)JuggleFrames;
            double x, y;
            if (p < 0.75)
            {
                var q = p / 0.75;
                x = 1 + 19 * q;
                y = 6 - 48 * q * (1 - q); // apex 6 rows above his head
            }
            else
            {
                var q = (p - 0.75) / 0.25;
                x = 20 - 19 * q;
                y = 7;
            }
            Block((int)Math.Round(x), (int)Math.Round(y), 2, 2, _balls[i], argb);
        }
    }

    /// <summary>Each leg a 4-pixel line from its hip towards its swinging tip.</summary>
    private void DrawSwingingLegs(LegTips tips, uint[] argb)
    {
        for (var leg = 0; leg < 4; leg++)
        {
            var tip = tips[leg];
            for (var i = 0; i <= 3; i++)
                Put(HipColumns[leg] + (int)Math.Round(tip.X * i / 9.0), HipRow + (int)Math.Round(tip.Y * i / 9.0), _body, argb);
        }
    }

    /// <summary>A yo-yo going up and down from his right hand.</summary>
    private void DrawYoyo(int frame, uint[] argb)
    {
        var t = frame % YoyoFrames / (double)YoyoFrames;
        var length = (int)Math.Round(6 * Math.Sin(t * Math.PI)); // down and back up
        for (var y = 0; y < length; y++) Block(20, 10 + y, 1, 1, _string, argb);
        Block(20, 10 + length, 2, 2, _balls[2], argb);
    }

    private void Draw((int X, int Y, uint Argb)[] pixels, uint[] argb, Func<int, bool>? columns = null, int dy = 0)
    {
        foreach (var (x, y, c) in pixels)
            if (columns is null || columns(x)) Put(x, y + dy, c, argb);
    }

    private void Block(int x, int y, int w, int h, uint colour, uint[] argb)
    {
        for (var dy = 0; dy < h; dy++)
            for (var dx = 0; dx < w; dx++)
                Put(x + dx, y + dy, colour, argb);
    }

    private void Dot(int x, int y, uint[] argb) => Put(x, y, _eyeColour, argb);

    /// <summary>Sets a pixel given in sheet coordinates.</summary>
    private void Put(int x, int y, uint colour, uint[] argb)
    {
        x += PadX;
        y += PadTop;
        if ((uint)x < Width && (uint)y < Height) argb[y * Width + x] = colour;
    }
}
