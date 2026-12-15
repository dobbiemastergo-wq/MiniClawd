using System.Text;

namespace MiniClawd.Body;

/// <summary>A horizontal edge he can stand on. <see cref="Window"/> is 0 for the floor (taskbar / screen bottom).</summary>
public readonly record struct Platform(double Left, double Right, double Y, nint Window)
{
    public bool Contains(double x) => x >= Left && x <= Right;
}

public readonly record struct Box(double Left, double Top, double Right, double Bottom);

/// <summary>Pure geometry for platforms, kept free of Win32 so it can be unit-tested.</summary>
public static class PlatformMath
{
    /// <summary>
    /// The parts of the edge [left, right] at height y that no box in <paramref name="above"/> covers.
    /// A box covers the edge where it spans y (top ≤ y &lt; bottom).
    /// </summary>
    public static List<(double Left, double Right)> VisibleParts(double left, double right, double y, IEnumerable<Box> above)
    {
        var parts = new List<(double Left, double Right)> { (left, right) };
        foreach (var b in above)
        {
            if (y < b.Top || y >= b.Bottom) continue;
            var next = new List<(double, double)>(parts.Count + 1);
            foreach (var (l, r) in parts)
            {
                if (b.Right <= l || b.Left >= r) { next.Add((l, r)); continue; }
                if (b.Left > l) next.Add((l, b.Left));
                if (b.Right < r) next.Add((b.Right, r));
            }
            parts = next;
            if (parts.Count == 0) break;
        }
        return parts;
    }

    /// <summary>
    /// The first platform his feet cross while moving from y0 down to y1 at x, or null.
    /// A platform exactly at y0 counts, so standing on it is stable.
    /// </summary>
    public static Platform? FirstCrossed(IEnumerable<Platform> platforms, double x, double y0, double y1)
    {
        Platform? best = null;
        foreach (var p in platforms)
        {
            if (!p.Contains(x) || p.Y < y0 - 0.5 || p.Y > y1) continue;
            if (best is null || p.Y < best.Value.Y) best = p;
        }
        return best;
    }
}

/// <summary>
/// What he can stand on right now: the visible top edges of normal app windows, and the bottom of each
/// monitor's work area (the top of the taskbar). Refreshed by <see cref="Scan"/>.
/// </summary>
public sealed class World
{
    private static readonly HashSet<string> IgnoredClasses =
        ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow"];

    private readonly List<Platform> _platforms = [];
    private readonly List<(nint Hwnd, Box Box)> _windows = [];
    private readonly StringBuilder _className = new(64);
    private nint _self;
    private readonly Native.EnumWindowsProc _collect;

    public World() => _collect = Collect;

    public IReadOnlyList<Platform> Platforms => _platforms;

    /// <summary>All monitors, outer bounds and work areas, in physical pixels.</summary>
    public Screen[] Screens { get; private set; } = Screen.AllScreens;

    private Rectangle _virtual = SystemInformation.VirtualScreen;

    /// <summary>The one screen he lives on (its device name), or null for all of them.</summary>
    public string? OnlyScreen { get; set; }

    /// <summary>The screens he may use: the chosen one if it's connected, otherwise all.</summary>
    public static Screen[] Allowed(string? only)
    {
        var all = Screen.AllScreens;
        if (only is null) return all;
        var chosen = all.Where(s => s.DeviceName == only).ToArray();
        return chosen.Length > 0 ? chosen : all;
    }

    /// <summary>
    /// Inside his drawer: the room, in room pixels × scale, instead of the screens. Its platforms (the floor, with
    /// <see cref="Platform.Window"/> 0, and the tops of furniture, with negative ids) replace the windows.
    /// </summary>
    public Rectangle? Room { get; set; }

    public IReadOnlyList<Platform> RoomPlatforms { get; set; } = [];

    public Rectangle VirtualBounds => Room ?? _virtual;

    /// <summary>How high he can fly at x: the top of the monitor there, or the room's ceiling.</summary>
    public double TopAt(double x, double y) => Room?.Top ?? ScreenAt(x, y).Bounds.Top;

    /// <param name="self">His own window, never a platform.</param>
    /// <param name="headroom">Height of his body: an edge too close to a monitor's top would hide him.</param>
    public void Scan(nint self, double headroom)
    {
        _self = self;
        if (Room is not null)
        {
            _platforms.Clear();
            _platforms.AddRange(RoomPlatforms);
            return;
        }
        Screens = Allowed(OnlyScreen);
        _virtual = Screens.Length == 1 ? Screens[0].Bounds : SystemInformation.VirtualScreen;

        _windows.Clear();
        Native.EnumWindows(_collect, 0);

        _platforms.Clear();
        for (var i = 0; i < _windows.Count; i++)
        {
            var (hwnd, b) = _windows[i];
            var monitor = Screen.FromRectangle(Rectangle.FromLTRB((int)b.Left, (int)b.Top, (int)b.Right, (int)b.Bottom));
            if (Screens.Length == 1 && monitor.DeviceName != Screens[0].DeviceName) continue;
            if (b.Top - headroom < monitor.Bounds.Top) continue; // maximized, or too high to see him

            var above = _windows.Take(i).Select(w => w.Box);
            var left = Math.Max(b.Left, monitor.Bounds.Left);
            var right = Math.Min(b.Right, monitor.Bounds.Right);
            foreach (var (l, r) in PlatformMath.VisibleParts(left, right, b.Top, above))
                if (r - l >= 8) _platforms.Add(new Platform(l, r, b.Top, hwnd));
        }

        foreach (var s in Screens)
            _platforms.Add(new Platform(s.WorkingArea.Left, s.WorkingArea.Right, s.WorkingArea.Bottom, 0));
    }

    public Screen ScreenAt(double x, double y) =>
        Screens.Length == 1 ? Screens[0] : Screen.FromPoint(new Point((int)x, (int)Math.Min(y, int.MaxValue)));

    /// <summary>The floor under x: the bottom of the work area of the monitor at that column.</summary>
    public Platform FloorAt(double x, double y)
    {
        if (Room is { } room)
            return RoomPlatforms.FirstOrDefault(p => p.Window == 0, new Platform(room.Left, room.Right, room.Bottom, 0));
        var s = ScreenAt(x, y).WorkingArea;
        return new Platform(s.Left, s.Right, s.Bottom, 0);
    }

    /// <summary>The live frame of a window, or null once it has closed, minimized, hidden or been cloaked.</summary>
    public static Box? Frame(nint hwnd)
    {
        if (!Native.IsWindow(hwnd) || !Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd) || Native.IsCloaked(hwnd))
            return null;
        return Native.TryGetFrame(hwnd, out var r) ? new Box(r.Left, r.Top, r.Right, r.Bottom) : null;
    }

    private bool Collect(nint hwnd, nint _)
    {
        if (hwnd == _self || !Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd)) return true;

        var ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
        // Normal app windows only: what Alt-Tab would show. Overlays and tool windows are skipped.
        if ((ex & Native.WS_EX_TRANSPARENT) != 0) return true;
        var appWindow = (ex & Native.WS_EX_APPWINDOW) != 0;
        if (!appWindow && ((ex & Native.WS_EX_TOOLWINDOW) != 0 || (ex & Native.WS_EX_NOACTIVATE) != 0 ||
                           Native.GetWindow(hwnd, Native.GW_OWNER) != 0))
            return true;
        if (Native.IsCloaked(hwnd)) return true;

        _className.Clear();
        Native.GetClassName(hwnd, _className, _className.Capacity);
        if (IgnoredClasses.Contains(_className.ToString())) return true;

        if (!Native.TryGetFrame(hwnd, out var r) || r.Width < 120 || r.Height < 60) return true;
        _windows.Add((hwnd, new Box(r.Left, r.Top, r.Right, r.Bottom)));
        return true;
    }
}
