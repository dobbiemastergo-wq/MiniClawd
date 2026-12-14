namespace MiniClawd.Sensors;

/// <summary>
/// Windows and apps: opened, closed, focused, minimized, maximized, moved, resized, snapped; apps launched, closed,
/// crashed or not responding; the Start menu; virtual desktop switches; the busy cursor. Runs on the sensor
/// thread. Only app names (the .exe) are used, never window titles.
/// </summary>
internal sealed class WindowSensor(Action<string, string?> publish, Func<double> clock, Action<Action, int> later)
{
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private readonly Dictionary<nint, uint> _windows = [];
    private readonly Dictionary<uint, int> _windowsPerApp = [];
    private readonly Dictionary<uint, string?> _names = [];
    private readonly List<nint> _hooks = [];
    private Win32.WinEventProc? _proc;
    private IVirtualDesktopManager? _desktops;
    private Guid _desktop;
    private double _lastDesktopSwitch = double.MinValue;

    // The window in front, checked a few times a second.
    private nint _front;
    private bool _frontZoomed;
    private string? _frontSnap;
    private double _hungSince = double.NaN;
    private bool _hung;
    private nint _waitCursor, _startingCursor;
    private double _busySince = double.NaN;
    private bool _busy;

    public void Start()
    {
        _proc = OnEvent;
        const uint flags = Win32.WINEVENT_OUTOFCONTEXT | Win32.WINEVENT_SKIPOWNPROCESS;
        _hooks.Add(Win32.SetWinEventHook(Win32.EVENT_SYSTEM_FOREGROUND, Win32.EVENT_SYSTEM_FOREGROUND, 0, _proc, 0, 0, flags));
        _hooks.Add(Win32.SetWinEventHook(Win32.EVENT_SYSTEM_MOVESIZESTART, Win32.EVENT_SYSTEM_MOVESIZEEND, 0, _proc, 0, 0, flags));
        _hooks.Add(Win32.SetWinEventHook(Win32.EVENT_SYSTEM_MINIMIZESTART, Win32.EVENT_SYSTEM_MINIMIZEEND, 0, _proc, 0, 0, flags));
        _hooks.Add(Win32.SetWinEventHook(Win32.EVENT_OBJECT_DESTROY, Win32.EVENT_OBJECT_HIDE, 0, _proc, 0, 0, flags));
        // A notification pops up: the shell un-hides its notification window (no notification content is read).
        _hooks.Add(Win32.SetWinEventHook(Win32.EVENT_OBJECT_UNCLOAKED, Win32.EVENT_OBJECT_UNCLOAKED, 0, _proc, 0, 0, flags));
        _waitCursor = Win32.LoadCursor(0, Win32.IDC_WAIT);
        _startingCursor = Win32.LoadCursor(0, Win32.IDC_APPSTARTING);
        try
        {
            _desktops = (IVirtualDesktopManager?)Activator.CreateInstance(
                Type.GetTypeFromCLSID(new Guid("aa509086-5ca9-4c25-8f95-589d3c07b48a"))!);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidCastException)
        {
            _desktops = null; // desktop switches then only come from Ctrl+Win+arrow
        }

        // Windows that are already open don't count as opened.
        Win32.EnumWindows((hwnd, _) =>
        {
            if (IsAppWindow(hwnd, out var pid)) Track(hwnd, pid);
            return true;
        }, 0);
        _front = Win32.GetForegroundWindow();
        _frontZoomed = Win32.IsZoomed(_front);
        _frontSnap = SnapOf(_front);
        DesktopOf(_front, out _desktop);
    }

    public void Stop()
    {
        foreach (var hook in _hooks) Win32.UnhookWinEvent(hook);
        _hooks.Clear();
    }

    private void OnEvent(nint hook, uint evt, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != Win32.OBJID_WINDOW || idChild != 0 || hwnd == 0) return;
        switch (evt)
        {
            case Win32.EVENT_OBJECT_UNCLOAKED:
                if (Win32.ClassName(hwnd) != "Windows.UI.Core.CoreWindow") break;
                Win32.GetWindowThreadProcessId(hwnd, out var shellPid);
                if (!WindowRules.IsNotificationHost(Name(shellPid))) break;
                // The notification centre and quick settings live in the same app, but they take the focus and
                // are tall; a notification doesn't and isn't. Look again once it has settled.
                later(() =>
                {
                    if (Win32.IsWindow(hwnd) && !Win32.Cloaked(hwnd) && Win32.GetForegroundWindow() != hwnd
                        && Win32.GetWindowRect(hwnd, out var r) && r.Bottom - r.Top < (Win32.WorkArea(hwnd).Bottom - Win32.WorkArea(hwnd).Top) / 2)
                        publish("notification.shown", null);
                }, 400);
                break;

            case Win32.EVENT_OBJECT_SHOW:
                if (!_windows.ContainsKey(hwnd) && IsAppWindow(hwnd, out var pid))
                {
                    var app = Name(pid);
                    if (WindowRules.IsCrashReporter(app)) publish("app.crashed", null);
                    var first = !_windowsPerApp.ContainsKey(pid);
                    Track(hwnd, pid);
                    publish("window.opened", app);
                    if (first) publish("app.launched", app);
                }
                break;

            case Win32.EVENT_OBJECT_HIDE or Win32.EVENT_OBJECT_DESTROY:
                if (_windows.Remove(hwnd, out var gone))
                {
                    var app = Name(gone);
                    publish("window.closed", app);
                    if (--_windowsPerApp[gone] <= 0)
                    {
                        _windowsPerApp.Remove(gone);
                        _names.Remove(gone);
                        publish("app.closed", app);
                    }
                }
                break;

            case Win32.EVENT_SYSTEM_FOREGROUND:
            {
                Win32.GetWindowThreadProcessId(hwnd, out var fpid);
                if (fpid == _ownPid) break;
                var app = Name(fpid);
                if (WindowRules.IsStartMenu(app)) publish("shell.start", null);
                else publish("window.focused", app);
                CheckDesktop(hwnd);
                break;
            }

            case Win32.EVENT_SYSTEM_MOVESIZEEND:
                if (_windows.TryGetValue(hwnd, out var moved))
                {
                    publish("window.moved", Name(moved));
                    if (SnapOf(hwnd) is { } snap && hwnd == _front && snap != _frontSnap) publish("window.snapped", Name(moved));
                    if (hwnd == _front) _frontSnap = SnapOf(hwnd);
                }
                break;

            case Win32.EVENT_SYSTEM_MINIMIZESTART:
                if (_windows.TryGetValue(hwnd, out var min)) publish("window.minimized", Name(min));
                break;

            case Win32.EVENT_SYSTEM_MINIMIZEEND:
                if (_windows.TryGetValue(hwnd, out var restored)) publish("window.restored", Name(restored));
                break;
        }
    }

    /// <summary>A few times a second: the front window's maximize and snap state, hangs, and the busy cursor.</summary>
    public void Poll()
    {
        var t = clock();
        var front = Win32.GetForegroundWindow();
        Win32.GetWindowThreadProcessId(front, out var pid);
        if (front != 0 && pid != _ownPid)
        {
            var zoomed = Win32.IsZoomed(front);
            var snap = SnapOf(front);
            if (front == _front)
            {
                if (zoomed && !_frontZoomed) publish("window.maximized", Name(pid));
                if (!zoomed && _frontZoomed && !Win32.IsIconic(front)) publish("window.unmaximized", Name(pid));
                if (snap is not null && snap != _frontSnap) publish("window.snapped", Name(pid));
            }
            (_front, _frontZoomed, _frontSnap) = (front, zoomed, snap);

            // Not Responding: Windows says so after about 5 s of no answer; he reacts once it lasts 2 s more.
            if (Win32.IsHungAppWindow(front))
            {
                if (double.IsNaN(_hungSince)) _hungSince = t;
                if (!_hung && t - _hungSince >= 2)
                {
                    _hung = true;
                    publish("app.hung", Name(pid));
                }
            }
            else
            {
                _hungSince = double.NaN;
                if (_hung)
                {
                    _hung = false;
                    publish("app.responsive", Name(pid));
                }
            }
        }

        var cursor = new Win32.CURSORINFO { Size = System.Runtime.InteropServices.Marshal.SizeOf<Win32.CURSORINFO>() };
        var spinning = Win32.GetCursorInfo(ref cursor) && (cursor.Cursor == _waitCursor || cursor.Cursor == _startingCursor);
        if (spinning)
        {
            if (double.IsNaN(_busySince)) _busySince = t;
            if (!_busy && t - _busySince >= 1)
            {
                _busy = true;
                publish("cursor.busy", null);
            }
        }
        else
        {
            _busySince = double.NaN;
            if (_busy)
            {
                _busy = false;
                publish("cursor.ready", null);
            }
        }
    }

    /// <summary>Called when Ctrl+Win+arrow switched desktops, so the window check doesn't report it twice.</summary>
    public void DesktopSwitchedByKeys() => _lastDesktopSwitch = clock();

    private void CheckDesktop(nint hwnd)
    {
        if (!DesktopOf(hwnd, out var desktop) || desktop == _desktop) return;
        var first = _desktop == Guid.Empty;
        _desktop = desktop;
        if (first || clock() - _lastDesktopSwitch < 1.5) return;
        _lastDesktopSwitch = clock();
        publish("desktop.switched", null);
    }

    private bool DesktopOf(nint hwnd, out Guid desktop)
    {
        desktop = Guid.Empty;
        try
        {
            return _desktops is not null && hwnd != 0 && _desktops.GetWindowDesktopId(hwnd, out desktop) == 0 && desktop != Guid.Empty;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    private static string? SnapOf(nint hwnd)
    {
        if (hwnd == 0 || Win32.IsZoomed(hwnd) || Win32.IsIconic(hwnd)) return null;
        var r = Win32.Frame(hwnd);
        var w = Win32.WorkArea(hwnd);
        return WindowRules.Snap(r.Left, r.Top, r.Right, r.Bottom, w.Left, w.Top, w.Right, w.Bottom);
    }

    private void Track(nint hwnd, uint pid)
    {
        _windows[hwnd] = pid;
        _windowsPerApp[pid] = _windowsPerApp.GetValueOrDefault(pid) + 1;
    }

    private string? Name(uint pid)
    {
        if (!_names.TryGetValue(pid, out var name)) _names[pid] = name = Win32.ProcessName(pid);
        return name;
    }

    /// <summary>A real app window: top-level, visible, with a title bar, not a tool window, popup or cloaked.</summary>
    private bool IsAppWindow(nint hwnd, out uint pid)
    {
        pid = 0;
        if (Win32.GetAncestor(hwnd, Win32.GA_ROOT) != hwnd || !Win32.IsWindowVisible(hwnd)) return false;
        var style = Win32.GetWindowLong(hwnd, Win32.GWL_STYLE);
        var ex = Win32.GetWindowLong(hwnd, Win32.GWL_EXSTYLE);
        if ((style & Win32.WS_CAPTION) != Win32.WS_CAPTION || (ex & Win32.WS_EX_TOOLWINDOW) != 0) return false;
        if (Win32.GetWindow(hwnd, Win32.GW_OWNER) != 0 && (ex & Win32.WS_EX_APPWINDOW) == 0) return false;
        if (Win32.Cloaked(hwnd)) return false;
        Win32.GetWindowThreadProcessId(hwnd, out pid);
        return pid != _ownPid;
    }
}
