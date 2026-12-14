namespace MiniClawd.Sensors;

/// <summary>
/// Turns key presses into a few kinds of moment: typing fast, Enter, Backspace mashing, Caps Lock, shortcuts,
/// screenshots and shell combos. Only these are kept; which keys you type is looked at for this and then
/// forgotten, never stored or logged. Times are in seconds.
/// </summary>
public sealed class KeyboardMeter
{
    private const int Back = 0x08, Tab = 0x09, Enter = 0x0D, Capital = 0x14, Snapshot = 0x2C, Left = 0x25, Right = 0x27;
    private const int Shift = 0x10, Ctrl = 0x11, Alt = 0x12, LWin = 0x5B, RWin = 0x5C;
    private const int LShift = 0xA0, RShift = 0xA1, LCtrl = 0xA2, RCtrl = 0xA3, LAlt = 0xA4, RAlt = 0xA5;

    /// <summary>Key presses in <see cref="FastWindow"/> seconds that count as typing fast (about 70 words a minute).</summary>
    public const int FastKeys = 12;
    public const double FastWindow = 2;

    private readonly HashSet<int> _down = [];
    private readonly Queue<double> _presses = new(), _backspaces = new(), _undos = new();
    private bool _ctrl, _alt, _shift, _win, _altTabbed;
    private double _lastFast = double.MinValue;

    /// <summary>A key went down or up. <paramref name="capsOn"/>: whether Caps Lock is on after this press.</summary>
    public IReadOnlyList<string> Key(int vk, bool down, double t, bool capsOn = false)
    {
        switch (vk)
        {
            case Ctrl or LCtrl or RCtrl: _ctrl = down; return [];
            case Shift or LShift or RShift: _shift = down; return [];
            case Alt or LAlt or RAlt:
                _alt = down;
                if (!down) _altTabbed = false;
                return [];
            case LWin or RWin: _win = down; return [];
        }

        if (!down)
        {
            _down.Remove(vk);
            return [];
        }
        if (!_down.Add(vk)) return []; // held down: auto-repeat isn't a new press

        if (_win && vk == Tab) return ["shell.taskview"];
        if (_ctrl && _win && vk is Left or Right) return ["desktop.switched"];
        if (vk == Snapshot || _win && _shift && vk == 'S') return ["shortcut.screenshot"];
        if (_alt && vk == Tab)
        {
            if (_altTabbed) return [];
            _altTabbed = true;
            return ["shell.alttab"];
        }
        if (_ctrl && !_alt)
        {
            switch (vk)
            {
                case 'C': return ["shortcut.copy"];
                case 'X': return ["shortcut.cut"];
                case 'V': return ["shortcut.paste"];
                case 'S': return ["shortcut.save"];
                case 'Z':
                    return Burst(_undos, t, 3, 3) ? ["shortcut.undo", "shortcut.undo.spam"] : ["shortcut.undo"];
            }
            return [];
        }
        if (_alt || _win) return [];

        var events = new List<string>(2);
        switch (vk)
        {
            case Capital:
                events.Add(capsOn ? "keyboard.capslock.on" : "keyboard.capslock.off");
                return events;
            case Enter:
                events.Add("keyboard.enter");
                break;
            case Back:
                if (Burst(_backspaces, t, 6, 2.5)) events.Add("keyboard.backspace.spam");
                break;
        }

        _presses.Enqueue(t);
        while (_presses.Count > 0 && t - _presses.Peek() > FastWindow) _presses.Dequeue();
        if (_presses.Count >= FastKeys && t - _lastFast >= 1)
        {
            _lastFast = t;
            events.Add("keyboard.fast");
        }
        return events;
    }

    /// <summary>True (and starts over) when <paramref name="count"/> presses landed within <paramref name="seconds"/>.</summary>
    private static bool Burst(Queue<double> times, double t, int count, double seconds)
    {
        times.Enqueue(t);
        while (times.Count > 0 && t - times.Peek() > seconds) times.Dequeue();
        if (times.Count < count) return false;
        times.Clear();
        return true;
    }
}
