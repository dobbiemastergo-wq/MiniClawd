using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MiniClawd.Sensors;

/// <summary>How hard the PC works and how warm the graphics card is. Read every couple of seconds; all cheap.</summary>
internal sealed class HardwareSensor(Action<string, string?> publish) : IDisposable
{
    private readonly LoadMeter _cpu = new(85, 50, 10), _memory = new(90, 80, 6), _gpu = new(90, 50, 10), _heat = new(80, 70, 10);
    private long _idle, _total;
    private nint _query, _gpuCounter;
    private uint _adapter;
    private bool _gpuReady;

    public void Start()
    {
        Win32Sys.GetSystemTimes(out _idle, out var kernel, out var user);
        _total = kernel + user;
        if (Win32Sys.PdhOpenQuery(null, 0, out _query) == 0
            && Win32Sys.PdhAddEnglishCounter(_query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", 0, out _gpuCounter) == 0)
            _gpuReady = Win32Sys.PdhCollectQueryData(_query) == 0;
        _adapter = FindAdapterWithTemperature();
    }

    public void Poll(double t)
    {
        Win32Sys.GetSystemTimes(out var idle, out var kernel, out var user);
        var total = kernel + user;
        if (total > _total)
        {
            var busy = 100.0 * (1 - (double)(idle - _idle) / (total - _total));
            Report(_cpu.Feed(busy, t), "cpu", busy);
        }
        _idle = idle;
        _total = total;

        var memory = new Win32Sys.MEMORYSTATUSEX { Length = (uint)Marshal.SizeOf<Win32Sys.MEMORYSTATUSEX>() };
        if (Win32Sys.GlobalMemoryStatusEx(ref memory)) Report(_memory.Feed(memory.MemoryLoad, t), "memory", memory.MemoryLoad);

        if (_gpuReady && GpuLoad() is { } gpu) Report(_gpu.Feed(gpu, t), "gpu", gpu);

        if (_adapter != 0 && Temperature(_adapter) is { } celsius)
        {
            var change = _heat.Feed(celsius, t);
            if (change is not null) publish(change.Value ? "gpu.hot" : "gpu.cool", $"{celsius:F0}°C");
        }
    }

    private void Report(bool? change, string what, double value)
    {
        if (change is not null) publish(what + (change.Value ? ".high" : ".normal"), $"{value:F0}%");
    }

    /// <summary>3D engine use, summed over every app (what Task Manager shows as GPU "3D").</summary>
    private double? GpuLoad()
    {
        if (Win32Sys.PdhCollectQueryData(_query) != 0) return null;
        uint size = 0, count = 0;
        Win32Sys.PdhGetFormattedCounterArray(_gpuCounter, Win32Sys.PDH_FMT_DOUBLE, ref size, ref count, 0);
        if (size == 0) return null;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (Win32Sys.PdhGetFormattedCounterArray(_gpuCounter, Win32Sys.PDH_FMT_DOUBLE, ref size, ref count, buffer) != 0) return null;
            // PDH_FMT_COUNTERVALUE_ITEM_W: name pointer, then { status, (padding), double }.
            var stride = IntPtr.Size + 16;
            double sum = 0;
            for (var i = 0; i < count; i++)
                sum += BitConverter.Int64BitsToDouble(Marshal.ReadInt64(buffer, i * stride + IntPtr.Size + 8));
            return Math.Min(100, sum);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>The first graphics adapter whose driver reports a temperature (no admin needed), or 0.</summary>
    private static unsafe uint FindAdapterWithTemperature()
    {
        var e = new Win32Sys.D3DKMT_ENUMADAPTERS2();
        if (Win32Sys.D3DKMTEnumAdapters2(ref e) != 0 || e.NumAdapters == 0) return 0;
        var adapters = new Win32Sys.D3DKMT_ADAPTERINFO[e.NumAdapters];
        fixed (Win32Sys.D3DKMT_ADAPTERINFO* p = adapters)
        {
            e.Adapters = (nint)p;
            if (Win32Sys.D3DKMTEnumAdapters2(ref e) != 0) return 0;
        }
        for (var i = 0; i < e.NumAdapters; i++)
            if (adapters[i].Adapter != 0 && Temperature(adapters[i].Adapter) is > 0)
                return adapters[i].Adapter;
        return 0;
    }

    private static unsafe double? Temperature(uint adapter)
    {
        var perf = new Win32Sys.D3DKMT_ADAPTER_PERFDATA();
        var query = new Win32Sys.D3DKMT_QUERYADAPTERINFO
        {
            Adapter = adapter, Type = Win32Sys.KMTQAITYPE_ADAPTERPERFDATA, Data = (nint)(&perf),
            DataSize = (uint)sizeof(Win32Sys.D3DKMT_ADAPTER_PERFDATA),
        };
        return Win32Sys.D3DKMTQueryAdapterInfo(ref query) == 0 && perf.Temperature > 0 ? perf.Temperature / 10.0 : null;
    }

    public void Dispose()
    {
        if (_query != 0) Win32Sys.PdhCloseQuery(_query);
        _query = 0;
    }
}

/// <summary>Internet gone and back, and big downloads (bytes received per second, nothing else).</summary>
internal sealed class NetworkSensor(Action<string, string?> publish) : IDisposable
{
    private readonly LoadMeter _download = new(4, 0.5, 15); // MB/s
    private readonly Lock _gate = new();
    private bool _online = true, _reportedLost;
    private long _bytes = -1;
    private double _bytesAt;
    private CancellationTokenSource? _pending;

    public void Start()
    {
        _online = Online();
        NetworkChange.NetworkAddressChanged += OnChange;
        NetworkChange.NetworkAvailabilityChanged += OnAvailability;
    }

    private void OnAvailability(object? sender, NetworkAvailabilityEventArgs e) => OnChange(sender, e);

    /// <summary>Connections flap while they're being set up; only a change that lasts 3 s counts.</summary>
    private void OnChange(object? sender, EventArgs e)
    {
        CancellationTokenSource next;
        lock (_gate)
        {
            _pending?.Cancel();
            _pending = next = new CancellationTokenSource();
        }
        Task.Delay(3000, next.Token).ContinueWith(t =>
        {
            if (t.IsCanceled) return;
            var online = Online();
            lock (_gate)
            {
                if (online == _online) return;
                _online = online;
                if (!online)
                {
                    _reportedLost = true;
                    publish("network.lost", null);
                }
                else if (_reportedLost)
                {
                    _reportedLost = false;
                    publish("network.back", null);
                }
            }
        }, TaskScheduler.Default);
    }

    /// <summary>A real connection is up: an interface (not loopback or a tunnel) with a gateway.</summary>
    private static bool Online()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Any(n =>
                n.OperationalStatus == OperationalStatus.Up
                && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                && n.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(System.Net.IPAddress.Any)
                                                                  && !g.Address.Equals(System.Net.IPAddress.IPv6Any)));
        }
        catch (NetworkInformationException)
        {
            return true;
        }
    }

    /// <summary>Every 8 seconds: how fast is stuff coming in?</summary>
    public void Poll(double t)
    {
        long bytes = 0;
        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                if (n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                    bytes += n.GetIPStatistics().BytesReceived;
        }
        catch (NetworkInformationException)
        {
            return;
        }
        if (_bytes >= 0 && bytes >= _bytes && t > _bytesAt)
        {
            var rate = (bytes - _bytes) / (t - _bytesAt) / 1_000_000;
            if (_download.Feed(rate, t) is { } big) publish(big ? "network.download.big" : "network.download.done", $"{rate:F1} MB/s");
        }
        _bytes = bytes;
        _bytesAt = t;
    }

    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= OnChange;
        NetworkChange.NetworkAvailabilityChanged -= OnAvailability;
        lock (_gate) _pending?.Cancel();
    }
}

/// <summary>
/// USB things, drives and game controllers plugged in or out (headphones come from the sound sensor). Uses
/// Windows' device notifications, which need no window; only the kind of device goes out.
/// </summary>
internal sealed class DeviceSensor : IDisposable
{
    private readonly Action<string, string?> _publish;
    private readonly List<nint> _handles = [];
    private readonly Win32Sys.CmNotifyCallback _callback; // kept alive while Windows may call it
    private readonly Lock _gate = new();
    private readonly List<string> _plugged = [], _unplugged = [];
    private Timer? _flush;

    public DeviceSensor(Action<string, string?> publish)
    {
        _publish = publish;
        _callback = OnDevice;
    }

    public void Start()
    {
        foreach (var kind in new[] { DeviceKinds.Usb, DeviceKinds.Hid, DeviceKinds.Disk })
        {
            var filter = new Win32Sys.CM_NOTIFY_FILTER
            {
                Size = (uint)Marshal.SizeOf<Win32Sys.CM_NOTIFY_FILTER>(), FilterType = Win32Sys.CM_NOTIFY_FILTER_TYPE_DEVICEINTERFACE,
                ClassGuid = kind, Rest = new byte[384],
            };
            if (Win32Sys.CM_Register_Notification(ref filter, 0, _callback, out var handle) == 0) _handles.Add(handle);
        }
        _flush = new Timer(_ => Flush());
    }

    private int OnDevice(nint notify, nint context, int action, nint data, int size)
    {
        if (action is not (Win32Sys.CM_NOTIFY_ACTION_DEVICEINTERFACEARRIVAL or Win32Sys.CM_NOTIFY_ACTION_DEVICEINTERFACEREMOVAL)) return 0;
        // CM_NOTIFY_EVENT_DATA: filter type, reserved, then the interface class and its symbolic link.
        var interfaceClass = Marshal.PtrToStructure<Guid>(data + 8);
        var link = Marshal.PtrToStringUni(data + 24) ?? "";
        if (DeviceKinds.Of(interfaceClass, link) is not { } kind) return 0;
        lock (_gate)
        {
            (action == Win32Sys.CM_NOTIFY_ACTION_DEVICEINTERFACEARRIVAL ? _plugged : _unplugged).Add(kind);
            _flush?.Change(1500, Timeout.Infinite); // one device shows up as several interfaces: wait for them all
        }
        return 0;
    }

    private void Flush()
    {
        string? plugged, unplugged;
        lock (_gate)
        {
            plugged = _plugged.Count > 0 ? DeviceKinds.Best(_plugged) : null;
            unplugged = _unplugged.Count > 0 ? DeviceKinds.Best(_unplugged) : null;
            _plugged.Clear();
            _unplugged.Clear();
        }
        if (plugged is not null) _publish(plugged == "controller" ? "device.controller.plugged" : "device.plugged", plugged);
        if (unplugged is not null) _publish("device.unplugged", unplugged);
    }

    public void Dispose()
    {
        foreach (var h in _handles) Win32Sys.CM_Unregister_Notification(h);
        _handles.Clear();
        _flush?.Dispose();
    }
}

/// <summary>
/// Sleep and wake, lock and unlock, display changes, dark and light mode, charger and battery, a pending Windows
/// update. Mostly Windows' own system events.
/// </summary>
internal sealed class SystemSensor(Action<string, string?> publish) : IDisposable
{
    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string RebootRequired = @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired";
    private readonly Battery _battery = new();
    private bool? _dark;
    private bool _updateNoted;
    private long _lastDisplay;

    public void Start()
    {
        _dark = Dark();
        Power();
        SystemEvents.PowerModeChanged += OnPower;
        SystemEvents.SessionSwitch += OnSession;
        SystemEvents.DisplaySettingsChanged += OnDisplay;
        SystemEvents.UserPreferenceChanged += OnPreference;
    }

    private void OnPower(object? sender, PowerModeChangedEventArgs e)
    {
        switch (e.Mode)
        {
            case PowerModes.Suspend: publish("system.sleep", null); break;
            case PowerModes.Resume: publish("system.wake", null); break;
            case PowerModes.StatusChange: Power(); break;
        }
    }

    private void OnSession(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock) publish("system.lock", null);
        else if (e.Reason == SessionSwitchReason.SessionUnlock) publish("system.unlock", null);
    }

    private void OnDisplay(object? sender, EventArgs e)
    {
        var now = Environment.TickCount64;
        if (now - Interlocked.Exchange(ref _lastDisplay, now) > 3000) publish("display.changed", null);
    }

    private void OnPreference(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General) return;
        var dark = Dark();
        if (dark is null || dark == _dark) return;
        _dark = dark;
        publish(dark.Value ? "theme.dark" : "theme.light", null);
    }

    private static bool? Dark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Personalize);
        return key?.GetValue("AppsUseLightTheme") is int light ? light == 0 : null;
    }

    /// <summary>Charger and battery; also polled now and then, as the percentage drifts without an event.</summary>
    public void Power()
    {
        if (!Win32Sys.GetSystemPowerStatus(out var s)) return;
        var hasBattery = (s.BatteryFlag & 128) == 0 && s.BatteryLifePercent != 255;
        foreach (var e in _battery.Update(hasBattery, s.ACLineStatus == 1, s.BatteryLifePercent)) publish(e, $"{s.BatteryLifePercent}%");
    }

    /// <summary>Windows Update is waiting for a restart (once per run).</summary>
    public void CheckUpdate()
    {
        if (_updateNoted) return;
        using var key = Registry.LocalMachine.OpenSubKey(RebootRequired);
        if (key is null) return;
        _updateNoted = true;
        publish("system.update.pending", null);
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPower;
        SystemEvents.SessionSwitch -= OnSession;
        SystemEvents.DisplaySettingsChanged -= OnDisplay;
        SystemEvents.UserPreferenceChanged -= OnPreference;
    }
}
