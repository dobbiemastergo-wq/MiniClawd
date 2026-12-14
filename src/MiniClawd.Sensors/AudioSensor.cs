using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace MiniClawd.Sensors;

/// <summary>
/// What's playing on your speakers: its beat, when it starts and stops, the volume and mute. A level meter is
/// checked once a second; only while something is actually playing does he listen in (WASAPI loopback), and the
/// sound is analysed on the fly, never recorded or kept. Follows the default output device and stops listening
/// while something is full screen. All audio work happens on thread-pool (MTA) threads, as Core Audio likes.
/// </summary>
internal sealed class AudioSensor(Action<string, string, string?> publish) : IDisposable
{
    private const float Audible = 0.01f;
    private readonly Lock _gate = new();
    private MMDeviceEnumerator? _devices;
    private MMDeviceNotificationClient? _deviceChanges;
    private MMDevice? _device;
    private WasapiRecorder? _recorder;
    private BeatDetector? _beats;
    private int _channels;
    private float[] _mono = [];
    private bool _paused, _muted, _disposed;
    private float _volume = -1;
    private Timer? _timer;
    private long _lastSound, _lastData;

    public void Start() => Task.Run(() =>
    {
        lock (_gate)
        {
            if (_disposed) return;
            try
            {
                _devices = new MMDeviceEnumerator();
                _deviceChanges = _devices.CreateNotificationClient(false);
                _deviceChanges.DefaultDeviceChanged += (_, e) =>
                {
                    if (e.Flow == DataFlow.Render && e.Role == Role.Multimedia) Task.Run(Reopen);
                };
                _deviceChanges.DeviceStateChanged += (_, e) => Task.Run(() => Headphones(e.DeviceId, e.NewState));
            }
            catch (COMException)
            {
                return; // no audio service
            }
            OpenDevice();
            _timer = new Timer(_ => Check(), null, 1000, 1000);
        }
    });

    /// <summary>Full screen: stop listening (volume and mute keep going).</summary>
    public void Pause() => Task.Run(() =>
    {
        lock (_gate)
        {
            _paused = true;
            StopListening();
        }
    });

    public void Resume() => Task.Run(() =>
    {
        lock (_gate) _paused = false;
    });

    private void Reopen()
    {
        lock (_gate)
        {
            if (_disposed) return;
            StopListening();
            CloseDevice();
            OpenDevice();
        }
    }

    /// <summary>Headphones or a headset plugged in (or connected over Bluetooth) or out.</summary>
    private void Headphones(string id, DeviceState state)
    {
        lock (_gate)
        {
            if (_disposed || _devices is null) return;
            try
            {
                using var device = _devices.GetDevice(id);
                if (device.DataFlow != DataFlow.Render) return;
                var formFactor = device.Properties.Contains(FormFactor) ? device.Properties[FormFactor].Value : null;
                if (formFactor is not (uint)3 and not (uint)5) return; // Headphones, Headset
            }
            catch (Exception e) when (e is COMException or ArgumentException or InvalidCastException)
            {
                return;
            }
        }
        if (state == DeviceState.Active) publish("device.headphones.plugged", "kind", "headphones");
        else if (state is DeviceState.Unplugged or DeviceState.NotPresent) publish("device.unplugged", "kind", "headphones");
    }

    private static readonly PropertyKey FormFactor = new(new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), 0);

    private void OpenDevice()
    {
        try
        {
            if (_devices is null || !_devices.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia, out var device)) return;
            _device = device;
            _volume = device.AudioEndpointVolume.MasterVolumeLevelScalar;
            _muted = device.AudioEndpointVolume.Mute;
            device.AudioEndpointVolume.OnVolumeNotification += OnVolume;
        }
        catch (COMException)
        {
            CloseDevice();
        }
    }

    private void CloseDevice()
    {
        try
        {
            if (_device is not null) _device.AudioEndpointVolume.OnVolumeNotification -= OnVolume;
        }
        catch (COMException)
        {
        }
        _device?.Dispose();
        _device = null;
    }

    /// <summary>Once a second: is anything playing? Start or stop listening to match.</summary>
    private void Check()
    {
        lock (_gate)
        {
            if (_disposed || _device is null) return;
            var now = Environment.TickCount64;
            float peak;
            try
            {
                peak = _device.AudioMeterInformation.MasterPeakValue;
            }
            catch (COMException)
            {
                return;
            }
            if (peak >= Audible) _lastSound = now;

            if (_recorder is null)
            {
                if (peak >= Audible && !_paused) StartListening();
                return;
            }
            // Windows sends nothing at all while nothing plays; tell the detector time is passing.
            if (now - Interlocked.Read(ref _lastData) >= 1000 && _beats?.Silence(1) is { } events) Send(events, _beats);
            if (now - _lastSound > 10_000) StopListening();
        }
    }

    private void StartListening()
    {
        try
        {
            _recorder = new WasapiRecorderBuilder().WithDevice(_device!).WithLoopbackCapture().WithSharedMode().WithPollingSync().WithBufferLength(80).Build();
            var format = _recorder.WaveFormat;
            if (format.BitsPerSample != 32 || format.Encoding is not (WaveFormatEncoding.IeeeFloat or WaveFormatEncoding.Extensible))
            {
                StopListening(); // the shared mix format is float on every modern Windows; anything else we skip
                return;
            }
            _channels = format.Channels;
            _beats = new BeatDetector(format.SampleRate);
            Interlocked.Exchange(ref _lastData, Environment.TickCount64);
            _recorder.DataAvailable += OnData;
            _recorder.StartRecording();
        }
        catch (COMException)
        {
            StopListening(); // the device is busy in exclusive mode, or gone
        }
    }

    private void StopListening()
    {
        if (_recorder is { } recorder)
        {
            recorder.DataAvailable -= OnData;
            try
            {
                recorder.StopRecording();
            }
            catch (COMException)
            {
            }
            recorder.Dispose();
        }
        if (_beats is { Playing: true }) publish("audio.stopped", "app", null);
        _recorder = null;
        _beats = null;
    }

    private void OnData(ReadOnlySpan<byte> data, AudioClientBufferFlags flags, long devicePosition, long qpc)
    {
        var beats = _beats;
        var channels = _channels;
        if (beats is null || channels == 0) return;
        Interlocked.Exchange(ref _lastData, Environment.TickCount64);
        var samples = MemoryMarshal.Cast<byte, float>(data);
        var frames = samples.Length / channels;
        if (_mono.Length < frames) _mono = new float[frames];
        var silent = (flags & AudioClientBufferFlags.Silent) != 0;
        for (var f = 0; f < frames; f++)
        {
            var sum = 0f;
            if (!silent)
                for (var c = 0; c < channels; c++) sum += samples[f * channels + c];
            _mono[f] = sum / channels;
        }
        if (beats.Feed(_mono.AsSpan(0, frames)) is { } events) Send(events, beats);
    }

    private void Send(List<string> events, BeatDetector beats)
    {
        foreach (var e in events)
            if (e == "audio.beat") publish(e, "bpm", beats.Bpm.ToString("F0", System.Globalization.CultureInfo.InvariantCulture));
            else publish(e, "app", null);
    }

    private void OnVolume(AudioVolumeNotificationData data)
    {
        if (data.Muted != _muted)
        {
            _muted = data.Muted;
            publish(_muted ? "audio.muted" : "audio.unmuted", "app", null);
        }
        if (_volume is >= 0 and < 0.8f && data.MasterVolume >= 0.8f && !data.Muted) publish("audio.loud", "volume", $"{data.MasterVolume:P0}");
        _volume = data.MasterVolume;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer?.Dispose();
            StopListening();
            CloseDevice();
            _deviceChanges?.Dispose();
            _devices?.Dispose();
        }
    }
}
