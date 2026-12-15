using System.Runtime.InteropServices;

namespace MiniClawd.Sensors;

/// <summary>
/// The low-level mouse and keyboard hooks. They run on the sensor thread and do almost nothing per event: hand it
/// to the meters and pass it straight on. Which keys you press is never stored or logged; only the meters'
/// moments (typing fast, a shortcut, …) leave here. <see cref="Uninstall"/> removes both hooks completely.
/// </summary>
internal sealed class InputSensor(Action<string> publish, Func<double> clock)
{
    private readonly KeyboardMeter _keyboard = new();
    private readonly MouseMeter _mouse = new();
    private Win32.HookProc? _keyboardProc, _mouseProc; // kept alive while hooked
    private nint _keyboardHook, _mouseHook;

    public bool Installed => _keyboardHook != 0 || _mouseHook != 0;

    public void Install()
    {
        if (Installed) return;
        _keyboard.Reset(); // key-ups missed while the hook was out
        var module = Win32.GetModuleHandle(null);
        _keyboardProc = OnKey;
        _mouseProc = OnMouse;
        _keyboardHook = Win32.SetWindowsHookEx(Win32.WH_KEYBOARD_LL, _keyboardProc, module, 0);
        _mouseHook = Win32.SetWindowsHookEx(Win32.WH_MOUSE_LL, _mouseProc, module, 0);
    }

    public void Uninstall()
    {
        if (_keyboardHook != 0) Win32.UnhookWindowsHookEx(_keyboardHook);
        if (_mouseHook != 0) Win32.UnhookWindowsHookEx(_mouseHook);
        _keyboardHook = _mouseHook = 0;
    }

    private nint OnKey(int code, nint wParam, nint lParam)
    {
        if (code >= 0)
        {
            var message = (int)wParam;
            var down = message is Win32.WM_KEYDOWN or Win32.WM_SYSKEYDOWN;
            if (down || message is Win32.WM_KEYUP or Win32.WM_SYSKEYUP)
            {
                var vk = Marshal.ReadInt32(lParam); // KBDLLHOOKSTRUCT.vkCode
                // Caps Lock hasn't toggled yet when the hook sees the press.
                var capsOn = vk == Win32.VK_CAPITAL && (Win32.GetKeyState(Win32.VK_CAPITAL) & 1) == 0;
                // The modifiers really held at a press (their own key-ups can get lost, e.g. after Win+L).
                Modifiers? held = down ? new(Held(Win32.VK_CONTROL), Held(Win32.VK_MENU), Held(Win32.VK_SHIFT),
                    Held(Win32.VK_LWIN) || Held(Win32.VK_RWIN)) : null;
                foreach (var e in _keyboard.Key(vk, down, clock(), capsOn, held)) publish(e);
            }
        }
        return Win32.CallNextHookEx(_keyboardHook, code, wParam, lParam);
    }

    private static bool Held(int vk) => (Win32.GetAsyncKeyState(vk) & 0x8000) != 0;

    private nint OnMouse(int code, nint wParam, nint lParam)
    {
        if (code >= 0)
        {
            // MSLLHOOKSTRUCT: pt.x, pt.y, mouseData (read in place: this runs for every mouse move).
            int x = Marshal.ReadInt32(lParam), y = Marshal.ReadInt32(lParam, 4);
            var t = clock();
            var events = (int)wParam switch
            {
                Win32.WM_MOUSEMOVE => _mouse.Move(x, y, t),
                Win32.WM_LBUTTONDOWN => _mouse.Button(true, true, x, y, t),
                Win32.WM_LBUTTONUP => _mouse.Button(true, false, x, y, t),
                Win32.WM_RBUTTONDOWN => _mouse.Button(false, true, x, y, t),
                Win32.WM_RBUTTONUP => _mouse.Button(false, false, x, y, t),
                Win32.WM_MOUSEWHEEL => _mouse.Wheel((short)(Marshal.ReadInt32(lParam, 8) >> 16), t),
                _ => [],
            };
            foreach (var e in events) publish(e);
        }
        return Win32.CallNextHookEx(_mouseHook, code, wParam, lParam);
    }
}
