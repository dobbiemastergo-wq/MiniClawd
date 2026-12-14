using MiniClawd.Body;

namespace MiniClawd.Body.Tests;

public class ClawdArtTests
{
    private readonly ClawdArt _art = ClawdArt.Load();

    [Fact]
    public void Sheet_has_every_part_the_code_uses()
    {
        string[] needed = ["body", "arms.out", "arms.up", "arms.down", "legs.stand", "legs.walk1", "legs.walk2",
            "legs.dangle1", "legs.dangle2", "legs.tuck", "legs.splay",
            "body.turn", "arm.reach", "arm.type1", "arm.type2", "arm.lift", "legs.turn", "legs.turn.sit"];
        Assert.All(needed, n => Assert.Contains(n, _art.PartNames));
    }

    public static TheoryData<ArmPose, LegPose, EyeStyle> SymmetricLooks => new()
    {
        { ArmPose.Out, LegPose.Stand, EyeStyle.Open },
        { ArmPose.Up, LegPose.Stand, EyeStyle.Wide },
        { ArmPose.Down, LegPose.Tuck, EyeStyle.Closed },
        { ArmPose.Out, LegPose.Splay, EyeStyle.Blink },
        { ArmPose.Up, LegPose.Stand, EyeStyle.Happy },
        { ArmPose.Out, LegPose.Stand, EyeStyle.Dizzy },
    };

    [Theory, MemberData(nameof(SymmetricLooks))]
    public void Looking_ahead_he_is_mirror_symmetric(ArmPose arms, LegPose legs, EyeStyle eyes)
    {
        var px = new uint[_art.Width * _art.Height];
        _art.Compose(new ClawdLook(arms, legs, eyes), px);
        for (var y = 0; y < _art.Height; y++)
            for (var x = 0; x < _art.Width / 2; x++)
                Assert.Equal(px[y * _art.Width + x], px[y * _art.Width + _art.Width - 1 - x]);
    }

    [Fact]
    public void Feet_sit_on_the_bottom_of_the_standing_legs()
    {
        var px = new uint[_art.Width * _art.Height];
        _art.Compose(new ClawdLook(), px);
        var (_, feetY) = ClawdArt.Feet(LegPose.Stand);
        var lowestRow = Enumerable.Range(0, _art.Height).Last(y => Enumerable.Range(0, _art.Width).Any(x => px[y * _art.Width + x] != 0));
        Assert.Equal(feetY, lowestRow + 1);
    }

    [Fact]
    public void Props_sheet_has_every_prop_the_code_uses()
    {
        string[] needed = ["laptop.folded", "laptop.half", "laptop.open", "laptop.open2", "book.side", "book.side2",
            "mug.side", "mug.side.sip", "game.side", "game.side2", "headphones", "wand"];
        Assert.All(needed, n => Assert.Contains(n, _art.PropNames));
    }

    [Fact]
    public void Props_and_toys_stay_inside_the_frame()
    {
        var px = new uint[_art.Width * _art.Height];
        foreach (var prop in _art.PropNames) _art.Compose(new ClawdLook(Prop: prop), px);
        for (var f = 0; f < ClawdArt.JuggleFrames; f++) _art.Compose(new ClawdLook(Toy: Toy.Juggle, Anim: f), px);
        for (var f = 0; f < ClawdArt.YoyoFrames; f++) _art.Compose(new ClawdLook(Toy: Toy.Yoyo, Anim: f), px);
    }

    [Fact]
    public void Props_change_the_frame()
    {
        var plain = new uint[_art.Width * _art.Height];
        var with = new uint[_art.Width * _art.Height];
        _art.Compose(new ClawdLook(), plain);
        foreach (var prop in _art.PropNames)
        {
            _art.Compose(new ClawdLook(Prop: prop), with);
            Assert.NotEqual(plain, with);
        }
    }

    [Fact]
    public void Swinging_legs_hanging_straight_match_the_standing_legs()
    {
        var hanging = new LegTip(0, 9);
        var swung = new uint[_art.Width * _art.Height];
        var stand = new uint[_art.Width * _art.Height];
        _art.Compose(new ClawdLook(Tips: new LegTips(hanging, hanging, hanging, hanging)), swung);
        _art.Compose(new ClawdLook(Legs: LegPose.Stand), stand);

        // Same columns, one row longer (they hang a pixel lower than he stands).
        var w = _art.Width;
        for (var y = 0; y < _art.Height - 1; y++)
            for (var x = 0; x < w; x++)
                if (stand[y * w + x] != 0) Assert.NotEqual(0u, swung[y * w + x]);
    }

    [Fact]
    public void Swinging_legs_follow_their_tips()
    {
        var px = new uint[_art.Width * _art.Height];
        var right = new LegTip(9, 6);
        _art.Compose(new ClawdLook(Tips: new LegTips(right, right, right, right)), px);
        var (feetX, _) = ClawdArt.Feet(LegPose.Stand);
        var hipX = ClawdArt.HipColumns[0] + ClawdArt.PadX;
        var tipY = ClawdArt.HipRow + ClawdArt.PadTop + 2;
        Assert.NotEqual(0u, px[tipY * _art.Width + hipX + 3]);
        Assert.True(feetX > hipX);
    }

    [Fact]
    public void Facing_right_is_the_mirror_of_facing_left()
    {
        var left = new uint[_art.Width * _art.Height];
        var right = new uint[_art.Width * _art.Height];
        var look = new ClawdLook(ArmPose.Type1, LegPose.TurnSit, Prop: "laptop.open", LookX: -1, Turned: true);
        _art.Compose(look, left);
        _art.Compose(look with { Flip = true }, right);
        for (var y = 0; y < _art.Height; y++)
            for (var x = 0; x < _art.Width; x++)
                Assert.Equal(left[y * _art.Width + x], right[y * _art.Width + _art.Width - 1 - x]);
    }

    [Fact]
    public void Turned_he_still_shows_both_eyes()
    {
        var px = new uint[_art.Width * _art.Height];
        _art.Compose(new ClawdLook(ArmPose.Reach, LegPose.TurnStand, LookX: -1, Turned: true), px);
        var eye = Art.Palette['k'];
        var row = 6 + ClawdArt.PadTop - 0;
        var eyes = Enumerable.Range(0, _art.Width).Count(x => px[row * _art.Width + x] == eye);
        Assert.Equal(2, eyes);
    }

    [Fact]
    public void Bad_row_width_is_reported()
    {
        var ex = Assert.Throws<FormatException>(() => ClawdArt.Parse("size 4 2\n@body 0\nOOO\n", Art.Palette));
        Assert.Contains("expected 4", ex.Message);
    }
}
