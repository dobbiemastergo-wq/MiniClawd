using MiniClawd.Body;

namespace MiniClawd.Body.Tests;

public class PlatformMathTests
{
    [Fact]
    public void Uncovered_edge_is_fully_visible()
    {
        var parts = PlatformMath.VisibleParts(0, 100, 50, []);
        Assert.Equal([(0d, 100d)], parts);
    }

    [Fact]
    public void Window_above_hides_the_middle_of_the_edge()
    {
        var parts = PlatformMath.VisibleParts(0, 100, 50, [new Box(30, 10, 60, 200)]);
        Assert.Equal([(0d, 30d), (60d, 100d)], parts);
    }

    [Fact]
    public void Window_that_ends_above_the_edge_does_not_hide_it()
    {
        var parts = PlatformMath.VisibleParts(0, 100, 50, [new Box(0, 0, 100, 50)]);
        Assert.Equal([(0d, 100d)], parts);
    }

    [Fact]
    public void Several_windows_can_hide_everything()
    {
        var parts = PlatformMath.VisibleParts(0, 100, 50, [new Box(-10, 0, 40, 60), new Box(40, 0, 120, 60)]);
        Assert.Empty(parts);
    }

    [Fact]
    public void Falling_lands_on_the_first_platform_crossed()
    {
        Platform[] platforms = [new(0, 100, 300, 1), new(0, 100, 200, 2), new(500, 600, 150, 3)];
        var hit = PlatformMath.FirstCrossed(platforms, 50, 100, 400);
        Assert.Equal(2, hit?.Window);
    }

    [Fact]
    public void Falling_beside_a_platform_misses_it()
    {
        Platform[] platforms = [new(0, 100, 200, 1)];
        Assert.Null(PlatformMath.FirstCrossed(platforms, 150, 100, 400));
    }

    [Fact]
    public void Platform_at_current_height_counts_so_standing_is_stable()
    {
        Platform[] platforms = [new(0, 100, 200, 1)];
        Assert.Equal(1, PlatformMath.FirstCrossed(platforms, 50, 200, 201)?.Window);
    }
}
