using System.Collections.Concurrent;

namespace MiniClawd.Sensors;

/// <summary>
/// A thread of its own with a Windows message loop: the input hooks and window events run here, so they never
/// wait on his drawing (and your mouse never waits on him). Work is handed over with <see cref="Post"/>.
/// </summary>
internal sealed class SensorThread : IDisposable
{
    private readonly Thread _thread;
    private readonly ConcurrentQueue<Action> _work = new();
    private readonly ManualResetEventSlim _ready = new();
    private uint _threadId;
    private Action? _cleanup;

    public SensorThread(string name)
    {
        _thread = new Thread(Loop) { Name = name, IsBackground = true, Priority = ThreadPriority.AboveNormal };
        _thread.SetApartmentState(ApartmentState.STA); // for the virtual desktop COM interface
    }

    public void Start(Action? cleanup = null)
    {
        _cleanup = cleanup;
        _thread.Start();
        _ready.Wait();
    }

    /// <summary>Runs <paramref name="action"/> on the sensor thread, soon.</summary>
    public void Post(Action action)
    {
        _work.Enqueue(action);
        Win32.PostThreadMessage(_threadId, Win32.WM_APP, 0, 0);
    }

    private void Loop()
    {
        _threadId = Win32.GetCurrentThreadId();
        Win32.PeekMessage(out _, 0, 0, 0, 0); // makes sure the thread has a message queue before anyone posts
        _ready.Set();
        while (Win32.GetMessage(out var msg, 0, 0, 0) > 0)
        {
            if (msg.Message == Win32.WM_APP)
            {
                while (_work.TryDequeue(out var action))
                {
                    try
                    {
                        action();
                    }
                    catch (Exception e)
                    {
                        System.Diagnostics.Debug.WriteLine($"Sensor: {e}");
                    }
                }
                continue;
            }
            Win32.TranslateMessage(ref msg);
            Win32.DispatchMessage(ref msg);
        }
        _cleanup?.Invoke();
    }

    public void Dispose()
    {
        if (!_thread.IsAlive) return;
        Win32.PostThreadMessage(_threadId, Win32.WM_QUIT, 0, 0);
        _thread.Join(TimeSpan.FromSeconds(2));
        _ready.Dispose();
    }
}
