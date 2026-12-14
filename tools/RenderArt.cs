// Renders sprite previews to PNG and rebuilds art/MiniClawd.ico (the .exe icon).
// Usage (from the repo root):  dotnet run tools/RenderArt.cs -- <preview-folder>
#:property TargetFramework=net10.0-windows
#:property UseWindowsForms=true
#:property PublishAot=false
#:project ../src/MiniClawd.Body/MiniClawd.Body.csproj

using System.Drawing.Imaging;
using MiniClawd.Body;

var outDir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "MiniClawdArt");
Directory.CreateDirectory(outDir);
const int scale = 12;

// Single-grid sprites (the icons).
foreach (var file in Directory.GetFiles(Path.Combine("art", "sprites"), "icon*.txt"))
{
    var name = Path.GetFileNameWithoutExtension(file);
    var sprite = PixelSprite.Parse(File.ReadAllText(file), Art.Palette);
    using var bmp = Art.ToBitmap(sprite, sprite.Width * scale, sprite.Height * scale);
    bmp.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
}

// Clawd poses from the part sheet and props, in rows.
var clawd = ClawdArt.Parse(File.ReadAllText(Path.Combine("art", "sprites", "clawd.txt")), Art.Palette,
    File.ReadAllText(Path.Combine("art", "sprites", "props.txt")));
var hang = new LegTip(0, 9);
var swing = new LegTip(5, 7);
ClawdLook[][] rows =
[
    [
        new(), new(Eyes: EyeStyle.Blink), new(LookX: -1), new(LookX: 1, LookY: -1),
        new(Legs: LegPose.Walk1), new(Legs: LegPose.Walk2),
        new(ArmPose.Up, LegPose.Dangle1, EyeStyle.Wide), new(ArmPose.Up, LegPose.Dangle2, EyeStyle.Wide),
        new(ArmPose.Down, LegPose.Tuck), new(ArmPose.Down, LegPose.Tuck, EyeStyle.Closed), new(Legs: LegPose.Splay),
    ],
    [
        new(ArmPose.Up, Eyes: EyeStyle.Happy), new(Eyes: EyeStyle.Dizzy), new(RightArm: ArmPose.Up, Eyes: EyeStyle.Happy),
        new(ArmPose.Up, Eyes: EyeStyle.Wide, Tips: new LegTips(hang, hang, hang, hang)),
        new(ArmPose.Up, Eyes: EyeStyle.Wide, Tips: new LegTips(swing, swing, swing, swing)),
        new(Toy: Toy.Juggle, Anim: 0, LookY: -1), new(Toy: Toy.Juggle, Anim: 20, LookY: -1, Arms: ArmPose.Up),
        new(Toy: Toy.Yoyo, Anim: 8, LookX: 1, LookY: 1),
        new(Prop: "wand", RightArm: ArmPose.Up, LookX: 1, LookY: -1),
        new(ArmPose.Up, Legs: LegPose.Tuck, Eyes: EyeStyle.Closed),
    ],
    [
        // Laptop: wind-up, fetch it folded, open it, put it down, turn, sit and type.
        new(Eyes: EyeStyle.Blink, LookX: -1),
        new(ArmPose.Up, RightArm: ArmPose.Out, Prop: "laptop.folded", LookX: -1, LookY: -1),
        new(ArmPose.Up, RightArm: ArmPose.Out, Prop: "laptop.half", LookX: -1, LookY: -1),
        new(Prop: "laptop.open", PropDY: 2, LookX: -1),
        new(ArmPose.Reach, LegPose.TurnStand, Prop: "laptop.open", PropDY: 2, LookX: -1, Turned: true),
        new(ArmPose.Type1, LegPose.TurnSit, Prop: "laptop.open", LookX: -1, Turned: true),
        new(ArmPose.Type2, LegPose.TurnSit, Prop: "laptop.open2", LookX: -1, Turned: true),
        new(ArmPose.Reach, LegPose.TurnSit, Prop: "laptop.open", LookX: -1, LookY: -1, Turned: true),
        new(ArmPose.Type1, LegPose.TurnSit, Prop: "laptop.open", LookX: -1, Turned: true, Flip: true),
    ],
    [
        new(ArmPose.Lift, LegPose.TurnSit, Prop: "book.side", LookX: -1, Turned: true),
        new(ArmPose.Lift, LegPose.TurnSit, Prop: "book.side2", LookX: -1, LookY: 1, Turned: true),
        new(ArmPose.Reach, LegPose.TurnSit, Prop: "mug.side", LookX: -1, Turned: true),
        new(ArmPose.Lift, LegPose.TurnSit, Prop: "mug.side.sip", Eyes: EyeStyle.Closed, LookX: -1, Turned: true),
        new(ArmPose.Type1, LegPose.TurnSit, Prop: "game.side", LookX: -1, LookY: 1, Turned: true),
        new(ArmPose.Type2, LegPose.TurnSit, Prop: "game.side2", LookX: -1, LookY: 1, Turned: true, Flip: true),
        new(ArmPose.Up, Prop: "headphones", PropDY: -3, LookY: -1),
        new(ArmPose.Down, LegPose.Tuck, Prop: "headphones", Eyes: EyeStyle.Happy),
    ],
    [
        // Claude Code: a hat per model, thinking, reading with glasses, hammering, searching, browsing, compacting.
        new(Hat: "hat.opus"), new(Hat: "hat.sonnet"), new(Hat: "hat.haiku"), new(Hat: "hat.fable"),
        new(ArmPose.Type1, LegPose.TurnSit, Prop: "laptop.open", LookX: -1, Turned: true, Hat: "hat.sonnet"),
        new(LookY: -1, LookX: 1, RightArm: ArmPose.Up),
        new(ArmPose.Lift, LegPose.TurnSit, Prop: "book.side", Extra: "glasses.turn", LookX: -1, Turned: true),
        new(RightArm: ArmPose.Up, Prop: "hammer.up", Extra: "plank", LookX: 1, LookY: 1),
        new(RightArm: ArmPose.Out, Prop: "hammer.down", Extra: "plank", LookX: 1, LookY: 1, Eyes: EyeStyle.Closed),
        new(RightArm: ArmPose.Out, Prop: "magnifier", LookX: 1, Eyes: EyeStyle.Wide),
        new(Prop: "binoculars", Hat: "hat.opus"),
    ],
];
var buffer = new uint[clawd.Width * clawd.Height];
var columns = rows.Max(r => r.Length);
using (var sheet = new Bitmap(columns * (clawd.Width + 2) * scale, rows.Length * (clawd.Height + 2) * scale))
using (var g = Graphics.FromImage(sheet))
{
    g.Clear(Color.FromArgb(40, 40, 40));
    for (var r = 0; r < rows.Length; r++)
        for (var i = 0; i < rows[r].Length; i++)
        {
            clawd.Compose(rows[r][i], buffer);
            using var frame = Art.ToBitmap(buffer, clawd.Width, clawd.Height, scale);
            g.DrawImageUnscaled(frame, i * (clawd.Width + 2) * scale, r * (clawd.Height + 2) * scale);
        }
    sheet.Save(Path.Combine(outDir, "clawd-poses.png"), ImageFormat.Png);
}
// His drawer: the starter room, every wallpaper and floor, and all the furniture.
{
    var home = HomeArt.Parse(File.ReadAllText(Path.Combine("art", "sprites", "home.txt")), Art.Palette);
    const int rw = HomeCatalogue.RoomWidth, rh = HomeCatalogue.RoomHeight, roomScale = 6;
    var rooms = new List<uint[]>();
    var layouts = new List<HomeLayout> { HomeLayout.Starter(home.Size) };
    var full = new HomeLayout { Wallpaper = "night", Floor = "carpet" };
    full.Place("bookshelf", 0, 0, home.Size);
    full.Place("tv", 16, 0, home.Size);
    full.Place("beanbag", 34, 0, home.Size);
    full.Place("desk", 50, 0, home.Size);
    full.Place("aquarium", 72, 0, home.Size);
    full.Place("lights", 2, 2, home.Size);
    full.Place("poster", 34, 8, home.Size);
    full.Place("picture", 50, 10, home.Size);
    full.Place("clock", 62, 6, home.Size);
    full.Place("window", 72, 6, home.Size);
    layouts.Add(full);
    for (var i = 0; i < HomeCatalogue.Wallpapers.Count; i++)
        layouts.Add(new HomeLayout { Wallpaper = HomeCatalogue.Wallpapers[i].Id, Floor = HomeCatalogue.Floors[i % HomeCatalogue.Floors.Count].Id });
    foreach (var layout in layouts)
    {
        var roomPixels = new uint[rw * rh];
        home.PaintRoom(layout, roomPixels, night: layout == full);
        rooms.Add(roomPixels);
    }
    using var sheet = new Bitmap(2 * (rw + 2) * roomScale, (rooms.Count + 1) / 2 * (rh + 2) * roomScale);
    using var g = Graphics.FromImage(sheet);
    g.Clear(Color.FromArgb(40, 40, 40));
    for (var i = 0; i < rooms.Count; i++)
    {
        using var frame = Art.ToBitmap(rooms[i], rw, rh, roomScale);
        g.DrawImageUnscaled(frame, i % 2 * (rw + 2) * roomScale, i / 2 * (rh + 2) * roomScale);
    }
    sheet.Save(Path.Combine(outDir, "drawer-rooms.png"), ImageFormat.Png);
}
Console.WriteLine($"previews -> {outDir}");

// .ico with PNG-compressed entries (supported since Windows Vista).
int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
var images = sizes.Select(s =>
{
    using var bmp = Art.AppIcon(s);
    using var ms = new MemoryStream();
    bmp.Save(ms, ImageFormat.Png);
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
