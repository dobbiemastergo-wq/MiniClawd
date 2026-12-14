namespace MiniClawd.Sensors;

/// <summary>
/// Finds the beat in what's playing: bass energy that jumps well above its recent average is a kick; kicks that
/// come at a steady pace (60–200 bpm) are music to dance to. Speech and one-off bangs don't make a steady pace.
/// Also says when sound starts and stops. Works on mono samples, block by block; nothing is kept but a second of
/// energy levels.
/// </summary>
public sealed class BeatDetector
{
    public const int BlockSize = 1024;
    private const double Jump = 1.45, MinGap = 0.28, Quiet = 0.003, Loud = 0.01;

    private readonly int _rate;
    private readonly double _lowPass;
    private readonly double[] _history = new double[48]; // about a second of blocks
    private int _filled, _next, _inBlock;
    private double _bass, _bassSum, _allSum;
    private double _time;
    private double _lastKick = double.MinValue;
    private readonly List<double> _kicks = [];

    private bool _playing;
    private double _loudSince = double.NaN, _quietSince = double.NaN;

    /// <summary>Whether sound has been playing (and not stopped since).</summary>
    public bool Playing => _playing;

    /// <summary>Beats per minute of the last steady beat, or 0.</summary>
    public double Bpm { get; private set; }

    public BeatDetector(int sampleRate)
    {
        _rate = sampleRate;
        _lowPass = 1 - Math.Exp(-2 * Math.PI * 150 / sampleRate); // keep the bass (kick drum)
    }

    /// <summary>Feeds mono samples in order; returns "audio.beat", "audio.playing" and "audio.stopped" moments.</summary>
    public List<string>? Feed(ReadOnlySpan<float> samples)
    {
        List<string>? events = null;
        foreach (var x in samples)
        {
            _bass += _lowPass * (x - _bass);
            _bassSum += _bass * _bass;
            _allSum += x * x;
            if (++_inBlock < BlockSize) continue;
            Block(ref events);
        }
        return events;
    }

    /// <summary>Time passes with nothing coming in (Windows sends no audio while nothing plays).</summary>
    public List<string>? Silence(double seconds)
    {
        List<string>? events = null;
        _time += seconds;
        Level(0, ref events);
        return events;
    }

    private void Block(ref List<string>? events)
    {
        var energy = _bassSum / BlockSize;
        var rms = Math.Sqrt(_allSum / BlockSize);
        _bassSum = _allSum = 0;
        _inBlock = 0;
        _time += (double)BlockSize / _rate;

        var average = 0.0;
        for (var i = 0; i < _filled; i++) average += _history[i];
        average = _filled > 0 ? average / _filled : 0;
        _history[_next] = energy;
        _next = (_next + 1) % _history.Length;
        _filled = Math.Min(_filled + 1, _history.Length);

        if (_filled >= _history.Length / 2 && energy > Jump * average && energy > 1e-5 && _time - _lastKick >= MinGap)
        {
            _lastKick = _time;
            if (Steady()) (events ??= []).Add("audio.beat");
        }
        Level(rms, ref events);
    }

    /// <summary>True when the last few kicks came at an even pace; sets <see cref="Bpm"/>.</summary>
    private bool Steady()
    {
        _kicks.Add(_time);
        _kicks.RemoveAll(k => _time - k > 4);
        if (_kicks.Count < 5) return false;
        var gaps = new List<double>(_kicks.Count - 1);
        for (var i = 1; i < _kicks.Count; i++) gaps.Add(_kicks[i] - _kicks[i - 1]);
        gaps.Sort();
        var median = gaps[gaps.Count / 2];
        if (median is < 0.3 or > 1.0) return false;
        var even = gaps.Count(g => Math.Abs(g - median) <= median * 0.2 || Math.Abs(g - 2 * median) <= median * 0.2);
        if (even < gaps.Count * 0.75) return false;
        // Snares and off-beats can make it hear double time; dance at a pace a little guy can keep up with.
        var bpm = 60 / median;
        while (bpm > 160) bpm /= 2;
        Bpm = bpm;
        return true;
    }

    private void Level(double rms, ref List<string>? events)
    {
        if (rms >= Loud)
        {
            _quietSince = double.NaN;
            if (double.IsNaN(_loudSince)) _loudSince = _time;
            if (!_playing && _time - _loudSince >= 1.5)
            {
                _playing = true;
                (events ??= []).Add("audio.playing");
            }
        }
        else if (rms < Quiet)
        {
            _loudSince = double.NaN;
            if (double.IsNaN(_quietSince)) _quietSince = _time;
            if (_playing && _time - _quietSince >= 3)
            {
                _playing = false;
                _kicks.Clear();
                Bpm = 0;
                (events ??= []).Add("audio.stopped");
            }
        }
    }
}
