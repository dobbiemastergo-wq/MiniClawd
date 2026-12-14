namespace MiniClawd.Brain;

/// <summary>A push on his mood from one event. Values are added to the 0–1 mood axes.</summary>
public readonly record struct MoodNudge(double Energy = 0, double Happiness = 0, double Nervousness = 0, double Grumpiness = 0);

/// <summary>
/// How he feels: four values from 0 to 1 that events push around and that slowly drift back to a
/// resting level. Energy's resting level follows the time of day (low late at night).
/// Mood picks which version of a reaction plays (a grumpy celebration is a half-hearted one).
/// </summary>
public sealed class Mood
{
    /// <summary>Time constant of the drift back to rest: after this long, about two thirds of a push is gone.</summary>
    public const double DriftSeconds = 180;

    public const double HappinessRest = 0.5, NervousnessRest = 0.1, GrumpinessRest = 0.1;

    /// <summary>Above this, grumpiness or nervousness colours his reactions.</summary>
    public const double Strong = 0.6;

    public double Energy { get; private set; }
    public double Happiness { get; private set; } = HappinessRest;
    public double Nervousness { get; private set; } = NervousnessRest;
    public double Grumpiness { get; private set; } = GrumpinessRest;

    public Mood(int hour) => Energy = EnergyRest(hour);

    /// <summary>Energy's resting level for an hour of the day (0–23).</summary>
    public static double EnergyRest(int hour) => hour switch
    {
        < 6 => 0.15,
        < 9 => 0.5,
        < 19 => 0.7,
        < 23 => 0.5,
        _ => 0.3,
    };

    /// <summary>Lets <paramref name="seconds"/> of drift towards the resting levels happen.</summary>
    public void Drift(double seconds, int hour)
    {
        if (seconds <= 0) return;
        var k = 1 - Math.Exp(-seconds / DriftSeconds);
        Energy += (EnergyRest(hour) - Energy) * k;
        Happiness += (HappinessRest - Happiness) * k;
        Nervousness += (NervousnessRest - Nervousness) * k;
        Grumpiness += (GrumpinessRest - Grumpiness) * k;
    }

    public void Nudge(MoodNudge n)
    {
        Energy = Clamp(Energy + n.Energy);
        Happiness = Clamp(Happiness + n.Happiness);
        Nervousness = Clamp(Nervousness + n.Nervousness);
        Grumpiness = Clamp(Grumpiness + n.Grumpiness);
    }

    /// <summary>Sets the values directly (the debug window's sliders).</summary>
    public void Set(double? energy = null, double? happiness = null, double? nervousness = null, double? grumpiness = null)
    {
        if (energy is { } e) Energy = Clamp(e);
        if (happiness is { } h) Happiness = Clamp(h);
        if (nervousness is { } n) Nervousness = Clamp(n);
        if (grumpiness is { } g) Grumpiness = Clamp(g);
    }

    /// <summary>The strongest feeling right now, as a reaction variant name.</summary>
    public string Variant =>
        Grumpiness > Strong ? Variants.Grumpy
        : Nervousness > Strong ? Variants.Nervous
        : Energy < 0.25 ? Variants.Sleepy
        : Happiness > 0.7 ? Variants.Happy
        : Variants.Normal;

    public override string ToString() =>
        $"energy {Energy:F2} · happy {Happiness:F2} · nervous {Nervousness:F2} · grumpy {Grumpiness:F2}";

    private static double Clamp(double v) => Math.Clamp(v, 0, 1);
}

/// <summary>The mood flavours a reaction can come in.</summary>
public static class Variants
{
    public const string Normal = "normal", Grumpy = "grumpy", Nervous = "nervous", Sleepy = "sleepy", Happy = "happy";
}
