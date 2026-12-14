using MiniClawd.Body;

namespace MiniClawd.Body.Tests;

public class ClawdArtTests
{
    private readonly ClawdArt _art = ClawdArt.Load();

    [Fact]
    public void Sheet_has_every_part_the_code_uses()
    {
        string[] needed = ["body", "arms.out", "arms.up", "arms.down", "legs.stand", "legs.walk1", "legs.walk2",
            "legs.dangle1", "legs.dangle2", "legs.tuck", "legs.splay"];
        Assert.All(needed, n => Assert.Contains(n, _art.PartNames));
    }

    public static TheoryData<ArmPose, LegPose, EyeStyle> SymmetricLooks => new()
    {
        { ArmPose.Out, LegPose.Stand, EyeStyle.Open },
        { ArmPose.Up, LegPose.Stand, EyeStyle.Wide },
        { ArmPose.Down, LegPose.Tuck, EyeStyle.Closed },
        { ArmPose.Out, LegPose.Splay, EyeStyle.Blink },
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
    public void Bad_row_width_is_reported()
    {
        var ex = Assert.Throws<FormatException>(() => ClawdArt.Parse("size 4 2\n@body 0\nOOO\n", Art.Palette));
        Assert.Contains("expected 4", ex.Message);
    }
}
