using MiniClawd.Brain;

namespace MiniClawd.Brain.Tests;

public class EventBusTests
{
    [Fact]
    public void Subscribers_receive_published_events()
    {
        var bus = new EventBus();
        var seen = new List<string>();
        bus.Subscribe(e => seen.Add(e.Type));

        bus.Publish(PetEvent.Now("window.maximized"));
        bus.Publish(PetEvent.Now("claude.done"));

        Assert.Equal(["window.maximized", "claude.done"], seen);
    }

    [Fact]
    public void Disposed_subscription_stops_receiving()
    {
        var bus = new EventBus();
        var count = 0;
        var sub = bus.Subscribe(_ => count++);

        bus.Publish(PetEvent.Now("a"));
        sub.Dispose();
        sub.Dispose(); // twice is harmless
        bus.Publish(PetEvent.Now("b"));

        Assert.Equal(1, count);
    }

    [Fact]
    public void Same_handler_subscribed_twice_is_removed_once_per_dispose()
    {
        var bus = new EventBus();
        var count = 0;
        Action<PetEvent> handler = _ => count++;
        var first = bus.Subscribe(handler);
        bus.Subscribe(handler);

        first.Dispose();
        bus.Publish(PetEvent.Now("a"));

        Assert.Equal(1, count);
    }
}
