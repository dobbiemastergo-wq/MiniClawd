namespace MiniClawd.Sensors.Tests;

public class KeyboardMeterTests
{
    private const int Ctrl = 0xA2, Alt = 0xA4, Win = 0x5B, Shift = 0xA0, Tab = 0x09, Enter = 0x0D, Back = 0x08, Caps = 0x14;

    private static List<string> Press(KeyboardMeter k, int vk, double t, bool caps = false)
    {
        var events = k.Key(vk, true, t, caps).ToList();
        events.AddRange(k.Key(vk, false, t + 0.01));
        return events;
    }

    [Fact]
    public void Fast_typing_is_noticed_slow_typing_is_not()
    {
        var slow = new KeyboardMeter();
        var events = Enumerable.Range(0, 20).SelectMany(i => Press(slow, 'A' + i % 26, i * 0.5)).ToList();
        Assert.DoesNotContain("keyboard.fast", events);

        var fast = new KeyboardMeter();
        events = Enumerable.Range(0, 20).SelectMany(i => Press(fast, 'A' + i % 26, i * 0.1)).ToList();
        Assert.Contains("keyboard.fast", events);
        Assert.True(events.Count(e => e == "keyboard.fast") <= 2, "at most once a second");
    }

    [Fact]
    public void Holding_a_key_down_is_one_press()
    {
        var k = new KeyboardMeter();
        var events = Enumerable.Range(0, 40).SelectMany(i => k.Key('A', true, i * 0.03)).ToList();
        Assert.DoesNotContain("keyboard.fast", events);
    }

    [Fact]
    public void Backspace_mashing_and_undo_spam()
    {
        var k = new KeyboardMeter();
        var events = Enumerable.Range(0, 6).SelectMany(i => Press(k, Back, i * 0.2)).ToList();
        Assert.Contains("keyboard.backspace.spam", events);

        k.Key(Ctrl, true, 10);
        var undo = Enumerable.Range(0, 3).SelectMany(i => Press(k, 'Z', 10 + i * 0.3)).ToList();
        Assert.Contains("shortcut.undo.spam", undo);
    }

    [Fact]
    public void Shortcuts_and_combos()
    {
        var k = new KeyboardMeter();
        k.Key(Ctrl, true, 0);
        Assert.Equal(["shortcut.copy"], Press(k, 'C', 0.1));
        Assert.Equal(["shortcut.save"], Press(k, 'S', 0.2));
        k.Key(Ctrl, false, 0.3);

        k.Key(Alt, true, 1);
        Assert.Equal(["shell.alttab"], Press(k, Tab, 1.1));
        Assert.Empty(Press(k, Tab, 1.2)); // still the same Alt-Tab
        k.Key(Alt, false, 1.3);
        k.Key(Alt, true, 2);
        Assert.Equal(["shell.alttab"], Press(k, Tab, 2.1));
        k.Key(Alt, false, 2.2);

        k.Key(Win, true, 3);
        Assert.Equal(["shell.taskview"], Press(k, Tab, 3.1));
        k.Key(Shift, true, 3.2);
        Assert.Equal(["shortcut.screenshot"], Press(k, 'S', 3.3));
        k.Key(Shift, false, 3.4);
        k.Key(Ctrl, true, 3.5);
        Assert.Equal(["desktop.switched"], Press(k, 0x27, 3.6));
        k.Key(Ctrl, false, 3.7);
        k.Key(Win, false, 3.8);

        Assert.Equal(["shortcut.screenshot"], Press(k, 0x2C, 4));
        Assert.Equal(["keyboard.capslock.on"], Press(k, Caps, 5, caps: true));
        Assert.Equal(["keyboard.enter"], Press(k, Enter, 6));
    }

    [Fact]
    public void A_lost_win_key_up_doesnt_silence_him()
    {
        // Win+L: Win and L go down, their key-ups happen on the lock screen where the hook can't see them.
        var k = new KeyboardMeter();
        var none = new Modifiers(false, false, false, false);
        k.Key(Win, true, 0);
        Assert.Empty(k.Key('L', true, 0.1, held: new Modifiers(false, false, false, true)));

        // Back at the desk: the real key state says nothing is held.
        Assert.Equal(["keyboard.enter"], k.Key(Enter, true, 60, held: none));
        k.Key(Enter, false, 60.1);
        Assert.Empty(k.Key('L', true, 61, held: none)); // L counts as a new press again, not as still held
        Assert.Contains("keyboard.fast", Enumerable.Range(0, 14).SelectMany(i => Press(k, 'A' + i, 62 + i * 0.1)));
    }

    [Fact]
    public void A_held_key_whose_key_up_got_lost_counts_again_later()
    {
        var k = new KeyboardMeter();
        k.Key(Enter, true, 0); // its key-up never arrives
        Assert.Empty(k.Key(Enter, true, 0.5)); // auto-repeat
        Assert.Equal(["keyboard.enter"], k.Key(Enter, true, 0.5 + KeyboardMeter.RepeatGap + 0.1));
    }

    [Fact]
    public void Reset_forgets_held_keys()
    {
        var k = new KeyboardMeter();
        k.Key(Ctrl, true, 0);
        k.Key(Enter, true, 0.1);
        k.Reset();
        Assert.Equal(["keyboard.enter"], k.Key(Enter, true, 0.2));
    }

    [Fact]
    public void Ordinary_keys_make_no_events_of_their_own()
    {
        var k = new KeyboardMeter();
        Assert.Empty(Press(k, 'H', 0));
        Assert.Empty(Press(k, 'I', 1));
    }
}

public class MouseMeterTests
{
    [Fact]
    public void A_wiggle_is_quick_left_right_shaking()
    {
        var m = new MouseMeter();
        var events = new List<string>();
        var t = 0.0;
        for (var i = 0; i < 10; i++)
            for (var step = 0; step < 5; step++)
            {
                t += 0.016;
                events.AddRange(m.Move(500 + (i % 2 == 0 ? step : 5 - step) * 10, 300, t));
            }
        Assert.Contains("mouse.wiggle", events);
    }

    [Fact]
    public void Slow_movement_is_neither_fast_nor_a_wiggle()
    {
        var m = new MouseMeter();
        var events = Enumerable.Range(0, 200).SelectMany(i => m.Move(i * 2, 300, i * 0.016)).ToList();
        Assert.Empty(events);
    }

    [Fact]
    public void A_flick_is_fast()
    {
        var m = new MouseMeter();
        var events = Enumerable.Range(0, 20).SelectMany(i => m.Move(i * 120, 300, i * 0.01)).ToList();
        Assert.Contains("mouse.fast", events);
    }

    [Fact]
    public void Rage_clicking_in_one_spot()
    {
        var m = new MouseMeter();
        var events = Enumerable.Range(0, 4).SelectMany(i =>
            m.Button(true, true, 400 + i, 300, i * 0.2).Concat(m.Button(true, false, 400 + i, 300, i * 0.2 + 0.05))).ToList();
        Assert.Contains("mouse.rageclick", events);

        var spread = new MouseMeter();
        events = Enumerable.Range(0, 4).SelectMany(i => spread.Button(true, true, 100 + i * 200, 300, i * 0.2)).ToList();
        Assert.DoesNotContain("mouse.rageclick", events);
    }

    [Fact]
    public void Drag_select_and_lots_of_scrolling()
    {
        var m = new MouseMeter();
        m.Move(100, 100, 0);
        m.Button(true, true, 100, 100, 0);
        for (var i = 1; i <= 10; i++) m.Move(100 + i * 10, 100 + i * 5, i * 0.03);
        Assert.Equal(["mouse.dragselect"], m.Button(true, false, 200, 150, 0.4));

        var events = Enumerable.Range(0, 16).SelectMany(i => m.Wheel(-120, 1 + i * 0.1)).ToList();
        Assert.Equal(["mouse.scroll.fast"], events);
    }
}

public class WindowRulesTests
{
    [Theory]
    [InlineData(0, 0, 960, 1040, "left")]
    [InlineData(960, 0, 1920, 1040, "right")]
    [InlineData(0, 0, 960, 520, "top-left")]
    [InlineData(960, 520, 1920, 1040, "bottom-right")]
    [InlineData(100, 100, 900, 800, null)]
    [InlineData(0, 0, 1920, 1040, null)]
    public void Snaps_to_halves_and_quarters(int l, int t, int r, int b, string? expected) =>
        Assert.Equal(expected, WindowRules.Snap(l, t, r, b, 0, 0, 1920, 1040));

    [Fact]
    public void Fullscreen_kinds()
    {
        Assert.Equal(Fullscreen.Game, WindowRules.Classify(3, null));
        Assert.Equal(Fullscreen.Video, WindowRules.Classify(2, "chrome"));
        Assert.Equal(Fullscreen.Game, WindowRules.Classify(2, "eldenring"));
        Assert.Equal(Fullscreen.Presentation, WindowRules.Classify(4, null));
        Assert.Equal(Fullscreen.None, WindowRules.Classify(5, "chrome"));
    }

    [Fact]
    public void Shell_apps()
    {
        Assert.True(WindowRules.IsStartMenu("StartMenuExperienceHost"));
        Assert.True(WindowRules.IsStartMenu("searchhost"));
        Assert.False(WindowRules.IsStartMenu("explorer"));
        Assert.True(WindowRules.IsCrashReporter("WerFault"));
    }
}
