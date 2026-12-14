using System.Runtime.InteropServices;

namespace MiniClawd.Body;

/// <summary>
/// Calls back on the UI thread at a steady rate, from 10 fps up to the monitor's refresh rate.
/// WinForms timers can't do better than ~64 Hz and drift; this uses a high-resolution waitable timer
/// on its own thread, so flying and dragging stay smooth while idle costs next to nothing.
/// </summary>
internal sealed class FrameClock : IDisposable
{
    private const uint CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 0x2, TIMER_ALL_ACCESS = 0x1F0003, INFINITE = 0xFFFFFFFF;

    private readonly Control _owner;
    private readonly Action _tick;
    private readonly Action _onUi;
    private readonly nint _timer;
    private readonly Thread _thread;
    private readonly AutoResetEvent _wake = new(false);
    private volatile bool _stop;
    private long _periodTicks; // 100 ns units; 0 = paused
    private int _pending;

    public FrameClock(Control owner, Action tick)
    {
        _owner = owner;
        _tick = tick;
        _onUi = () =>
        {
            Volatile.Write(ref _pending, 0);
            if (!_stop) _tick();
        };
        _timer = CreateWaitableTimerExW(0, null, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
        if (_timer == 0) _timer = CreateWaitableTimerExW(0, null, 0, TIMER_ALL_ACCESS); // older Windows
        _thread = new Thread(Run) { IsBackground = true, Name = "Mini Clawd frame clock", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>Frames per second; 0 pauses the clock entirely.</summary>
    public double Fps
    {
        set
        {
            var ticks = value <= 0 ? 0 : (long)(10_000_000 / value);
            if (Interlocked.Exchange(ref _periodTicks, ticks) != ticks) _wake.Set();
        }
    }

    private void Run()
    {
        while (!_stop)
        {
            var period = Interlocked.Read(ref _periodTicks);
            if (period == 0)
            {
                _wake.WaitOne();
                continue;
            }

            var due = -period; // negative = relative
            if (SetWaitableTimer(_timer, ref due, 0, 0, 0, false))
                WaitForMultipleObjects(2, [_timer, _wake.SafeWaitHandle.DangerousGetHandle()], false, INFINITE);
            else
                Thread.Sleep((int)Math.Max(1, period / 10_000));

            // At most one frame queued: if the UI thread is busy, skip rather than pile up.
            if (!_stop && _owner.IsHandleCreated && Interlocked.Exchange(ref _pending, 1) == 0)
            {
                try { _owner.BeginInvoke(_onUi); }
                catch (InvalidOperationException) { Volatile.Write(ref _pending, 0); } // window closing
            }
        }
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _thread.Join(500);
        if (_timer != 0) CloseHandle(_timer);
        _wake.Dispose();
    }

    /// <summary>The refresh rate of the monitor showing this screen, or 60 if Windows won't say.</summary>
    public static int RefreshRate(Screen screen)
    {
        var mode = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
        return EnumDisplaySettings(screen.DeviceName, -1, ref mode) && mode.dmDisplayFrequency > 1
            ? mode.dmDisplayFrequency
            : 60;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWaitableTimerExW(nint attributes, string? name, uint flags, uint access);

    [DllImport("kernel32.dll")]
    private static extern bool SetWaitableTimer(nint timer, ref long dueTime, int period, nint completion, nint arg, bool resume);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForMultipleObjects(uint count, nint[] handles, bool waitAll, uint milliseconds);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE mode);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }
}
