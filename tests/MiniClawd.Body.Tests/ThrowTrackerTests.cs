using MiniClawd.Body;

namespace MiniClawd.Body.Tests;

public class ThrowTrackerTests
{
    [Fact]
    public void Velocity_uses_only_the_last_100_ms()
    {
        var t = new ThrowTracker();
        t.Add(0.0, 0, 0);
        t.Add(0.5, 0, 0);     // held still for a while...
        t.Add(0.55, 50, 0);   // ...then flicked right
        t.Add(0.6, 100, -20);
        var (vx, vy) = t.Velocity(0.6);
        Assert.Equal(1000, vx, 1);  // 100 px in 0.1 s
        Assert.Equal(-200, vy, 1);
    }

    [Fact]
    public void Holding_still_before_release_gives_no_throw()
    {
        var t = new ThrowTracker();
        t.Add(0.0, 0, 0);
        t.Add(0.1, 300, 0);
        t.Add(1.0, 300, 0);
        Assert.Equal((0d, 0d), t.Velocity(1.0));
    }
}
