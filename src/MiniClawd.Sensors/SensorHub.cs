using System.Diagnostics;
using MiniClawd.Brain;

namespace MiniClawd.Sensors;

/// <summary>
/// The PC's sensors on a thread of their own, publishing to the event bus: windows and apps, mouse and keyboard,
/// notifications, the clipboard, mic and camera, the Recycle Bin, files, sound (which runs on its own), load and
/// heat, the network, devices, power and system events, and the clock. While
/// anything runs full screen (a game above all) the mouse and keyboard hooks are removed completely, for
/// anti-cheat safety, and he stops listening to the sound; both come back when it's gone. You can also switch the
/// input hooks off altogether, and any other sense (<see cref="SetOff"/>).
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
        _windows = new WindowSensor((type, app) => { if (On(Sense.WindowsAndApps)) Publish(type, app); }, Clock,
            (action, ms) => Task.Delay(ms).ContinueWith(_ => _thread.Post(action), TaskScheduler.Default));
        _privacy = new PrivacySensor((type, app) => { if (On(Sense.MicAndCamera)) Publish(type, app); });
        _clipboard = new ClipboardSensor((type, kind) => { if (On(Sense.Clipboard)) Publish(type, "kind", kind); });
        _recycleBin = new RecycleBinSensor((type, app) => { if (On(Sense.Files)) Publish(type, app); });
        _files = new FileSensor((type, kind) => { if (On(Sense.Files)) Publish(type, "kind", kind); });
        _audio = new AudioSensor((type, key, value) => { if (On(Sense.Sound)) Publish(type, key, value); });
        _hardware = new HardwareSensor((type, value) => { if (On(Sense.LoadAndHeat)) Publish(type, "value", value); });
        _network = new NetworkSensor((type, value) => { if (On(Sense.Network)) Publish(type, "value", value); });
        _devices = new DeviceSensor((type, kind) => { if (On(Sense.Devices)) Publish(type, "kind", kind); });
        _system = new SystemSensor((type, value) => { if (On(Sense.SystemAndTime)) Publish(type, "value", value); });
        _input = new InputSensor(type =>
        {
            if (type == "desktop.switched") _windows.DesktopSwitchedByKeys();
            Publish(type, null);
        }, Clock);
    }

    private volatile Sense[] _off = [];
    private bool _audioPaused;

    private bool On(Sense sense) => Array.IndexOf(_off, sense) < 0;

    /// <summary>
    /// Senses switched off in the settings: their events are dropped, and where that saves work they stop
    /// altogether (the mouse and keyboard hooks come out, sound capture stops, polling skips them).
    /// </summary>
    public void SetOff(IEnumerable<Sense> off)
    {
        _off = [.. off];
        _inputEnabled = On(Sense.MouseAndKeyboard);
        _thread.Post(() =>
        {
            UpdateInput();
            UpdateAudio();
        });
    }

    /// <summary>Whether the mouse and keyboard hooks are in right now (off in full screen, or when switched off).</summary>
    public bool InputActive => _inputActive;

    /// <summary>What's full screen right now, as of the last check.</summary>
    public Fullscreen Fullscreen => _fullscreen;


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
        if (On(Sense.Clipboard)) _clipboard.Poll();
        if (++_ticks % 4 == 0) // once a second
        {
            CheckFullscreen();
            if (On(Sense.MicAndCamera)) _privacy.Poll();
        }
        if (_ticks % 8 == 0) // every 2 s
        {
            if (On(Sense.Files)) _recycleBin.Poll();
            if (On(Sense.LoadAndHeat)) _hardware.Poll(Clock());
        }
        if (_ticks % 32 == 0 && On(Sense.Network)) _network.Poll(Clock()); // every 8 s (40-odd adapters take ~4 ms)
        if (_ticks % 120 == 1) // every 30 s; the clock keeps counting (breaks, mornings) even while switched off
            foreach (var e in _clockwork.Tick(DateTime.Now, Win32Sys.IdleSeconds()))
                if (On(Sense.SystemAndTime)) Publish(e, null);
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
        if (now == Fullscreen.None) Publish("fullscreen.off", null);
        else if (was == Fullscreen.None) Publish("fullscreen.on", now.ToString().ToLowerInvariant());
        UpdateInput();
        UpdateAudio();
    }

    /// <summary>Sound capture only while sound is switched on and nothing is full screen.</summary>
    private void UpdateAudio()
    {
        var pause = !On(Sense.Sound) || _fullscreen != Fullscreen.None;
        if (pause == _audioPaused) return;
        _audioPaused = pause;
        if (pause) _audio.Pause();
        else _audio.Resume();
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
