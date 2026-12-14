namespace MiniClawd.Brain;

/// <summary>
/// Sensors and the Claude bridge publish here; the brain (and the debug window) subscribe.
/// Thread-safe: sensors publish from their own threads.
/// </summary>
public sealed class EventBus
{
    private readonly Lock _gate = new();
    private Action<PetEvent>[] _subscribers = [];

    public IDisposable Subscribe(Action<PetEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_gate) _subscribers = [.. _subscribers, handler];
        return new Subscription(this, handler);
    }

    public void Publish(PetEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        // Copy-on-write array: publishing never takes the lock.
        foreach (var handler in Volatile.Read(ref _subscribers))
            handler(e);
    }

    private void Unsubscribe(Action<PetEvent> handler)
    {
        lock (_gate)
        {
            var i = Array.IndexOf(_subscribers, handler);
            if (i >= 0) _subscribers = [.. _subscribers[..i], .. _subscribers[(i + 1)..]];
        }
    }

    private sealed class Subscription(EventBus bus, Action<PetEvent> handler) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) bus.Unsubscribe(handler);
        }
    }
}
