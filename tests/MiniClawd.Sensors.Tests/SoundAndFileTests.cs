namespace MiniClawd.Sensors.Tests;

public class BeatDetectorTests
{
    private const int Rate = 48000;

    /// <summary>Kick drums (a short low thump) at a steady tempo over a quiet hiss.</summary>
    private static float[] Kicks(double bpm, double seconds, int seed = 1)
    {
        var random = new Random(seed);
        var samples = new float[(int)(Rate * seconds)];
        var period = 60 / bpm;
        for (var i = 0; i < samples.Length; i++)
        {
            var t = (double)i / Rate;
            var sinceKick = t % period;
            var kick = sinceKick < 0.12 ? Math.Sin(2 * Math.PI * 60 * sinceKick) * Math.Exp(-sinceKick * 30) * 0.8 : 0;
            samples[i] = (float)(kick + (random.NextDouble() - 0.5) * 0.04);
        }
        return samples;
    }

    private static List<string> Run(BeatDetector d, float[] samples)
    {
        var events = new List<string>();
        for (var i = 0; i < samples.Length; i += 480) // 10 ms packets, like Windows sends
            events.AddRange(d.Feed(samples.AsSpan(i, Math.Min(480, samples.Length - i))) ?? []);
        return events;
    }

    [Theory]
    [InlineData(90)]
    [InlineData(120)]
    [InlineData(150)]
    public void Finds_a_steady_beat_and_its_tempo(double bpm)
    {
        var d = new BeatDetector(Rate);
        var events = Run(d, Kicks(bpm, 12));
        var beats = events.Count(e => e == "audio.beat");
        Assert.Contains("audio.playing", events);
        Assert.InRange(beats, (int)(bpm / 60 * 12 * 0.6), (int)(bpm / 60 * 12) + 1);
        Assert.InRange(d.Bpm, bpm * 0.93, bpm * 1.07);
    }

    [Fact]
    public void Noise_and_talking_have_no_beat()
    {
        // Syllable-like bursts of voiced sound, 0.1-0.3 s long, with uneven gaps, like someone talking.
        var random = new Random(2);
        var samples = new float[Rate * 20];
        var at = 0;
        while (at < samples.Length)
        {
            var length = (int)(Rate * (0.1 + random.NextDouble() * 0.2));
            var pitch = 110 + random.NextDouble() * 120;
            for (var i = 0; i < length && at + i < samples.Length; i++)
            {
                var t = (double)i / Rate;
                samples[at + i] = (float)(Math.Sin(2 * Math.PI * pitch * t) * Math.Sin(Math.PI * i / length) * 0.3
                                          + (random.NextDouble() - 0.5) * 0.02);
            }
            at += length + (int)(Rate * (0.05 + random.NextDouble() * 0.5));
        }
        var events = Run(new BeatDetector(Rate), samples);
        Assert.True(events.Count(e => e == "audio.beat") < 3, $"{events.Count(e => e == "audio.beat")} beats in noise");
    }

    [Fact]
    public void Stops_when_the_music_does()
    {
        var d = new BeatDetector(Rate);
        Run(d, Kicks(120, 6));
        Assert.True(d.Playing);
        var events = new List<string>();
        for (var i = 0; i < 4; i++) events.AddRange(d.Silence(1) ?? []);
        Assert.Equal(["audio.stopped"], events);
        Assert.False(d.Playing);
        Assert.Equal(0, d.Bpm);
    }

    [Fact]
    public void Silence_is_not_playing()
    {
        var events = Run(new BeatDetector(Rate), new float[Rate * 5]);
        Assert.Empty(events);
    }
}

public class FileTests
{
    [Theory]
    [InlineData("holiday.JPG", "image")]
    [InlineData("setup.exe", "program")]
    [InlineData("song.mp3", "audio")]
    [InlineData("stuff.7z", "archive")]
    [InlineData("notes.pdf", "document")]
    [InlineData("thing.xyz", "file")]
    public void Kinds_come_from_the_extension(string name, string kind) => Assert.Equal(kind, FileKinds.Of(name));

    [Theory]
    [InlineData("movie.mp4", true)]
    [InlineData("Unconfirmed 1234.crdownload", false)]
    [InlineData("movie.mp4.part", false)]
    [InlineData("~$report.docx", false)]
    [InlineData("desktop.ini", false)]
    [InlineData(".hidden", false)]
    [InlineData("scratch.tmp", false)]
    public void Only_finished_files_count(string name, bool finished) => Assert.Equal(finished, FileKinds.IsFinished(name));

    [Theory]
    [InlineData("C:#Program Files#Zoom#bin#Zoom.exe", "Zoom")]
    [InlineData("Microsoft.WindowsCamera_8wekyb3d8bbwe", "Microsoft.WindowsCamera")]
    [InlineData("Discord.exe", "Discord")]
    public void Mic_and_camera_users_are_app_names(string key, string app) => Assert.Equal(app, PrivacySensor.AppName(key));
}
