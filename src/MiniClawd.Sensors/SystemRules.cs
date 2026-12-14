namespace MiniClawd.Sensors;

/// <summary>
/// Turns a reading (CPU %, °C, MB/s…) into "high" and "normal" moments, with hysteresis: it has to stay above
/// <paramref name="high"/> for <paramref name="hold"/> seconds to count as high, and below <paramref name="low"/> as
/// long to count as normal again. Short spikes don't count.
/// </summary>
public sealed class LoadMeter(double high, double low, double hold)
{
    private double _since = double.NaN;
    public bool High { get; private set; }

    /// <summary>Returns true when it just went high, false when it just went back to normal, null otherwise.</summary>
    public bool? Feed(double value, double t)
    {
        var crossing = High ? value <= low : value >= high;
        if (!crossing)
        {
            _since = double.NaN;
            return null;
        }
        if (double.IsNaN(_since)) _since = t;
        if (t - _since < hold) return null;
        _since = double.NaN;
        High = !High;
        return High;
    }
}

/// <summary>What kind of device a device interface is: a game controller, a drive, or some other USB thing.</summary>
public static class DeviceKinds
{
    public static readonly Guid Usb = new("A5DCBF10-6530-11D2-901F-00C04FB951ED");
    public static readonly Guid Hid = new("4D1E55B2-F16F-11CF-88CB-001111000030");
    public static readonly Guid Disk = new("53F56307-B6BF-11D0-94F2-00A0C91EFB8B");

    /// <summary>"controller", "drive", "usb", or null for things not worth a reaction (mice, keyboards' HID parts).</summary>
    public static string? Of(Guid interfaceClass, string link)
    {
        if (interfaceClass == Disk) return link.Contains("USBSTOR", StringComparison.OrdinalIgnoreCase) || link.Contains("SCSI", StringComparison.OrdinalIgnoreCase) ? "drive" : null;
        if (interfaceClass == Hid)
            return link.Contains("&IG_", StringComparison.OrdinalIgnoreCase) // XInput (Xbox) pads
                   || link.Contains("VID_054C", StringComparison.OrdinalIgnoreCase) // PlayStation
                   || link.Contains("VID_057E", StringComparison.OrdinalIgnoreCase) // Nintendo
                ? "controller" : null;
        return interfaceClass == Usb ? "usb" : null;
    }

    /// <summary>Of a few devices plugged in together (a controller shows up as USB and HID), the most telling.</summary>
    public static string Best(IEnumerable<string> kinds) =>
        kinds.OrderBy(k => k switch { "controller" => 0, "drive" => 1, _ => 2 }).First();
}

/// <summary>Charger and battery moments, from the power status.</summary>
public sealed class Battery
{
    private bool? _onPower;
    private int _percent = -1;

    public List<string> Update(bool hasBattery, bool onPower, int percent)
    {
        var events = new List<string>();
        if (!hasBattery) return events;
        if (_onPower is { } was && was != onPower) events.Add(onPower ? "power.plugged" : "power.unplugged");
        if (_percent >= 0 && !onPower)
        {
            if (_percent > 8 && percent <= 8) events.Add("battery.critical");
            else if (_percent > 20 && percent <= 20) events.Add("battery.low");
        }
        if (_percent is >= 0 and < 100 && percent >= 100 && onPower) events.Add("battery.full");
        _onPower = onPower;
        _percent = percent;
        return events;
    }
}

/// <summary>
/// You and the clock: good morning (the first time you're around in the morning), the weekend, being up late, and
/// long stretches at the PC without a break. Fed every half minute with the local time and how long since your last
/// input.
/// </summary>
public sealed class Clockwork
{
    public const double AwaySeconds = 5 * 60, StreakMinutes = 90;
    private DateOnly _greeted, _weekend;
    private DateTime _lastLate = DateTime.MinValue;
    private DateTime? _streakStart;
    private DateTime _lastTick = DateTime.MinValue;
    private bool _streakNoted;

    public List<string> Tick(DateTime now, double idleSeconds)
    {
        var events = new List<string>();
        // A long gap between ticks means the PC was asleep: that's a break too.
        var slept = now - _lastTick > TimeSpan.FromSeconds(AwaySeconds);
        _lastTick = now;
        if (idleSeconds >= AwaySeconds || slept)
        {
            _streakStart = null;
            _streakNoted = false;
        }
        if (idleSeconds >= AwaySeconds)
        {
            _streakStart = null;
            _streakNoted = false;
            return events;
        }

        var today = DateOnly.FromDateTime(now);
        if (now.Hour is >= 5 and < 12 && _greeted != today)
        {
            _greeted = today;
            events.Add("time.morning");
        }
        if (now.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday && now.Hour >= 5 && _weekend != today)
        {
            _weekend = today;
            events.Add("time.weekend");
        }
        if (now.Hour < 5 && now - _lastLate >= TimeSpan.FromHours(1))
        {
            _lastLate = now;
            events.Add("time.late");
        }

        _streakStart ??= now.AddSeconds(-idleSeconds);
        if (!_streakNoted && now - _streakStart >= TimeSpan.FromMinutes(StreakMinutes))
        {
            _streakNoted = true;
            events.Add("user.streak");
        }
        return events;
    }
}
