namespace MiniClawd.Sensors;

/// <summary>Which modifier keys are really held right now (from the keyboard's state, not from events).</summary>
public readonly record struct Modifiers(bool Ctrl, bool Alt, bool Shift, bool Win);

/// <summary>
/// Turns key presses into a few kinds of moment: typing fast, Enter, Backspace mashing, Caps Lock, shortcuts,
/// screenshots and shell combos. Only these are kept; which keys you type is looked at for this and then
/// forgotten, never stored or logged. Times are in seconds.
/// Some key-ups never arrive (Win+L and Ctrl+Alt+Del finish on the lock screen; the hook is out during full
/// screen), so nothing may stay "held" on events alone: modifiers come from the real key state when given, and a
/// key counts as held only while its auto-repeat keeps coming.
/// </summary>
public sealed class KeyboardMeter
{
    private const int Back = 0x08, Tab = 0x09, Enter = 0x0D, Capital = 0x14, Snapshot = 0x2C, Left = 0x25, Right = 0x27;
    private const int Shift = 0x10, Ctrl = 0x11, Alt = 0x12, LWin = 0x5B, RWin = 0x5C;
    private const int LShift = 0xA0, RShift = 0xA1, LCtrl = 0xA2, RCtrl = 0xA3, LAlt = 0xA4, RAlt = 0xA5;

    /// <summary>Key presses in <see cref="FastWindow"/> seconds that count as typing fast (about 70 words a minute).</summary>
    public const int FastKeys = 12;
    public const double FastWindow = 2;

    /// <summary>Longest gap between a press and its auto-repeat (Windows' longest repeat delay is 1 s).</summary>
    public const double RepeatGap = 1.1;

    private readonly Dictionary<int, double> _down = []; // key → when it last went down (or repeated)
    private readonly Queue<double> _presses = new(), _backspaces = new(), _undos = new();
    private bool _ctrl, _alt, _shift, _win, _altTabbed;
    private double _lastFast = double.MinValue;

    /// <summary>Forgets every held key, e.g. when the hook goes (back) in.</summary>
    public void Reset()
    {
        _down.Clear();
        _ctrl = _alt = _shift = _win = _altTabbed = false;
    }

    /// <summary>
    /// A key went down or up. <paramref name="capsOn"/>: whether Caps Lock is on after this press.
    /// <paramref name="held"/>: the modifiers really held at a press; they win over what key events said.
    /// </summary>
    public IReadOnlyList<string> Key(int vk, bool down, double t, bool capsOn = false, Modifiers? held = null)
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
        // Held down: auto-repeat isn't a new press. A press long after the last one means its key-up got lost.
        var repeat = _down.TryGetValue(vk, out var last) && t - last <= RepeatGap;
        _down[vk] = t;
        if (repeat) return [];
        if (held is { } m)
        {
            if (!m.Alt && _alt) _altTabbed = false;
            (_ctrl, _alt, _shift, _win) = (m.Ctrl, m.Alt, m.Shift, m.Win);
        }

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
