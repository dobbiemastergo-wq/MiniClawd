using System.Diagnostics;
using MiniClawd.Brain;

namespace MiniClawd.Sensors;

/// <summary>
/// The PC's sensors on a thread of their own, publishing to the event bus: windows and apps, mouse and keyboard,
/// notifications, the clipboard, mic and camera, the Recycle Bin, files, sound (which runs on its own), load and
/// heat, the network, devices, power and system events, and the clock. While
/// anything runs full screen (a game above all) the mouse and keyboard hooks are removed completely, for
/// anti-cheat safety, and he stops listening to the sound; both come back when it's gone. You can also switch the
/// input hooks off altogether (<see cref="InputEnabled"/>).
/// </summary>
public sealed class SensorHub : IDisposable
{
    private readonly EventBus _bus;
    private readonly SensorThread _thread = new("Mini Clawd sensors");
    private readonly Stopwatch _time = Stopwatch.StartNew();
    private readonly InputSensor _input;
    private readonly WindowSensor _windows;
    private readonly PrivacySensor _privacy;
    private readonly ClipboardSensor _clipboard;
    private readonly RecycleBinSensor _recycleBin;
    private readonly FileSensor _files;
    private readonly AudioSensor _audio;
    private readonly HardwareSensor _hardware;
    private readonly NetworkSensor _network;
    private readonly DeviceSensor _devices;
    private readonly SystemSensor _system;
    private readonly Clockwork _clockwork = new();
    private Timer? _timer;
    private int _ticks;
    private Fullscreen _fullscreen;
    private volatile bool _inputEnabled = true;
    private volatile bool _inputActive;

    public SensorHub(EventBus bus)
    {
        _bus = bus;
        _windows = new WindowSensor(Publish, Clock,
            (action, ms) => Task.Delay(ms).ContinueWith(_ => _thread.Post(action), TaskScheduler.Default));
        _privacy = new PrivacySensor(Publish);
        _clipboard = new ClipboardSensor((type, kind) => Publish(type, "kind", kind));
        _recycleBin = new RecycleBinSensor(Publish);
        _files = new FileSensor((type, kind) => Publish(type, "kind", kind));
        _audio = new AudioSensor(Publish);
        _hardware = new HardwareSensor((type, value) => Publish(type, "value", value));
        _network = new NetworkSensor((type, value) => Publish(type, "value", value));
        _devices = new DeviceSensor((type, kind) => Publish(type, "kind", kind));
        _system = new SystemSensor((type, value) => Publish(type, "value", value));
        _input = new InputSensor(type =>
        {
            if (type == "desktop.switched") _windows.DesktopSwitchedByKeys();
            Publish(type, null);
        }, Clock);
    }

    /// <summary>Whether the mouse and keyboard hooks are in right now (off in full screen, or when switched off).</summary>
    public bool InputActive => _inputActive;

    /// <summary>What's full screen right now, as of the last check.</summary>
    public Fullscreen Fullscreen => _fullscreen;

    /// <summary>Lets him notice your mouse and keyboard (on by default). Off removes the hooks.</summary>
    public bool InputEnabled
    {
        get => _inputEnabled;
        set
        {
            _inputEnabled = value;
            _thread.Post(UpdateInput);
        }
    }

    public void Start()
    {
        _thread.Start(cleanup: () =>
        {
            _input.Uninstall();
            _windows.Stop();
            _system.Dispose();
            _hardware.Dispose();
        });
        _thread.Post(() =>
        {
            _windows.Start();
            _privacy.Poll();
            _recycleBin.Poll();
            _hardware.Start();
            _system.Start(); // its system events window lives on this thread, which pumps messages
            _system.CheckUpdate();
            CheckFullscreen();
            UpdateInput();
        });
        _files.Start();
        _audio.Start();
        _network.Start();
        _devices.Start();
        _timer = new Timer(_ => _thread.Post(Tick), null, 250, 250);
    }

    private double Clock() => _time.Elapsed.TotalSeconds;

    private void Publish(string type, string? app) => Publish(type, "app", app);

    private void Publish(string type, string key, string? value) =>
        _bus.Publish(new PetEvent(type, DateTimeOffset.Now, value is null ? null : new Dictionary<string, string> { [key] = value }));

    private void Tick()
    {
        _windows.Poll();
        _clipboard.Poll();
        if (++_ticks % 4 == 0) // once a second
        {
            CheckFullscreen();
            _privacy.Poll();
        }
        if (_ticks % 8 == 0) // every 2 s
        {
            _recycleBin.Poll();
            _hardware.Poll(Clock());
        }
        if (_ticks % 32 == 0) _network.Poll(Clock()); // every 8 s (reading 40-odd network adapters takes ~4 ms)
        if (_ticks % 120 == 1) // every 30 s
            foreach (var e in _clockwork.Tick(DateTime.Now, Win32Sys.IdleSeconds())) Publish(e, null);
        if (_ticks % 240 == 0) _system.Power(); // the battery percentage drifts without an event
        if (_ticks % 2400 == 0) _system.CheckUpdate(); // every 10 min
    }

    private void CheckFullscreen()
    {
        Win32.GetWindowThreadProcessId(Win32.GetForegroundWindow(), out var pid);
        var state = Win32.SHQueryUserNotificationState(out var quns) == 0 ? quns : 0;
        var now = WindowRules.Classify(state, state == Win32.QUNS_BUSY ? Win32.ProcessName(pid) : null);
        if (now == _fullscreen) return;
        var was = _fullscreen;
        _fullscreen = now;
        if (now == Fullscreen.None)
        {
            Publish("fullscreen.off", null);
            _audio.Resume();
        }
        else if (was == Fullscreen.None)
        {
            Publish("fullscreen.on", now.ToString().ToLowerInvariant());
            _audio.Pause();
        }
        UpdateInput();
    }

    /// <summary>Hooks in when allowed and nothing is full screen; otherwise fully out.</summary>
    private void UpdateInput()
    {
        var want = _inputEnabled && _fullscreen == Fullscreen.None;
        if (want == _input.Installed) return;
        if (want) _input.Install();
        else _input.Uninstall();
        _inputActive = _input.Installed;
        Publish(_inputActive ? "sensors.input.on" : "sensors.input.off",
            !_inputEnabled ? "switched off" : _fullscreen != Fullscreen.None ? "full screen" : null);
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _thread.Dispose();
        _files.Dispose();
        _audio.Dispose();
        _network.Dispose();
        _devices.Dispose();
    }
}
