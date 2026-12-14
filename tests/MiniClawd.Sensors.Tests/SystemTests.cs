namespace MiniClawd.Sensors.Tests;

public class LoadMeterTests
{
    [Fact]
    public void Needs_to_stay_high_and_low_for_a_while()
    {
        var m = new LoadMeter(85, 50, 10);
        Assert.Null(m.Feed(95, 0));
        Assert.Null(m.Feed(40, 4)); // a spike, gone
        Assert.Null(m.Feed(95, 6));
        Assert.Null(m.Feed(95, 12));
        Assert.True(m.Feed(95, 16));
        Assert.Null(m.Feed(70, 20)); // between the lines: still high
        Assert.Null(m.Feed(30, 22));
        Assert.False(m.Feed(30, 32));
        Assert.False(m.High);
    }
}

public class DeviceKindTests
{
    [Theory]
    [InlineData("A5DCBF10-6530-11D2-901F-00C04FB951ED", @"\\?\USB#VID_1234&PID_5678#123#{a5dcbf10}", "usb")]
    [InlineData("4D1E55B2-F16F-11CF-88CB-001111000030", @"\\?\HID#VID_045E&PID_0B12&IG_00#7&abc#{4d1e55b2}", "controller")]
    [InlineData("4D1E55B2-F16F-11CF-88CB-001111000030", @"\\?\HID#VID_054C&PID_0CE6&MI_03#8&def#{4d1e55b2}", "controller")]
    [InlineData("4D1E55B2-F16F-11CF-88CB-001111000030", @"\\?\HID#VID_046D&PID_C52B&MI_00#mouse#{4d1e55b2}", null)]
    [InlineData("53F56307-B6BF-11D0-94F2-00A0C91EFB8B", @"\\?\USBSTOR#Disk&Ven_SanDisk#123#{53f56307}", "drive")]
    [InlineData("53F56307-B6BF-11D0-94F2-00A0C91EFB8B", @"\\?\STORAGE#Volume#internal#{53f56307}", null)]
    public void Kinds(string guid, string link, string? kind) => Assert.Equal(kind, DeviceKinds.Of(new Guid(guid), link));

    [Fact]
    public void A_controller_wins_over_its_usb_part() => Assert.Equal("controller", DeviceKinds.Best(["usb", "controller", "usb"]));
}

public class BatteryTests
{
    [Fact]
    public void Charger_low_critical_full()
    {
        var b = new Battery();
        Assert.Empty(b.Update(true, true, 50));
        Assert.Equal(["power.unplugged"], b.Update(true, false, 50));
        Assert.Equal(["battery.low"], b.Update(true, false, 20));
        Assert.Empty(b.Update(true, false, 15));
        Assert.Equal(["battery.critical"], b.Update(true, false, 8));
        Assert.Equal(["power.plugged"], b.Update(true, true, 8));
        Assert.Equal(["battery.full"], b.Update(true, true, 100));
        Assert.Empty(b.Update(true, true, 100));
    }

    [Fact]
    public void A_desktop_without_a_battery_says_nothing()
    {
        var b = new Battery();
        Assert.Empty(b.Update(false, true, 255));
        Assert.Empty(b.Update(false, false, 255));
    }
}

public class ClockworkTests
{
    private static readonly DateTime Monday = new(2026, 12, 14, 9, 0, 0);

    [Fact]
    public void Good_morning_once_a_day_and_only_when_youre_there()
    {
        var c = new Clockwork();
        Assert.Empty(c.Tick(Monday, idleSeconds: 3600)); // not at the PC
        Assert.Equal(["time.morning"], c.Tick(Monday.AddMinutes(1), 2));
        Assert.Empty(c.Tick(Monday.AddMinutes(2), 2));
        Assert.Equal(["time.morning"], c.Tick(Monday.AddDays(1), 2));
        Assert.Empty(c.Tick(Monday.AddDays(1).AddHours(5), 2)); // afternoon: no greeting
    }

    [Fact]
    public void Weekend_and_late_nights()
    {
        var c = new Clockwork();
        var saturday = new DateTime(2026, 12, 19, 13, 0, 0);
        Assert.Equal(["time.weekend"], c.Tick(saturday, 1));
        Assert.Empty(c.Tick(saturday.AddHours(1), 1));

        var late = new DateTime(2026, 12, 16, 1, 0, 0);
        Assert.Equal(["time.late"], c.Tick(late, 1));
        Assert.Empty(c.Tick(late.AddMinutes(30), 1));
        Assert.Equal(["time.late"], c.Tick(late.AddMinutes(61), 1));
    }

    [Fact]
    public void A_long_streak_without_a_break_is_noticed_once()
    {
        var c = new Clockwork();
        var start = new DateTime(2026, 12, 14, 14, 0, 0);
        var events = new List<string>();
        for (var m = 0; m <= 200; m++) events.AddRange(c.Tick(start.AddMinutes(m), 10));
        Assert.Single(events, e => e == "user.streak");

        // A real break resets it.
        events.Clear();
        c.Tick(start.AddMinutes(210), Clockwork.AwaySeconds + 1);
        for (var m = 211; m < 290; m++) events.AddRange(c.Tick(start.AddMinutes(m), 10));
        Assert.DoesNotContain("user.streak", events);
    }
}
