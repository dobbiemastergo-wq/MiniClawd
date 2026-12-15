using MiniClawd.Brain;

namespace MiniClawd.Brain.Tests;

public class SettingsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 5, 14, 0, 0, TimeSpan.Zero);

    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    private static PetEvent At(double seconds, string type) => new(type, T0 + S(seconds));

    // ---- Settings -----------------------------------------------------------------------------

    [Fact]
    public void Defaults_are_medium_size_fully_visible_everything_on()
    {
        var s = new PetSettings();
        Assert.Equal(3, s.Size);
        Assert.Equal(100, s.Opacity);
        Assert.Equal(2, s.Liveliness);
        Assert.All(Enum.GetValues<Sense>(), sense => Assert.True(s.On(sense)));
        Assert.False(s.QuietHours);
        Assert.True(s.Drawer && s.ShowBuddies && s.ShowClones && s.ShowHats);
    }

    [Fact]
    public void Senses_switch_off_and_on_again()
    {
        var s = new PetSettings().With(Sense.Sound, false).With(Sense.Clipboard, false).With(Sense.Sound, false);
        Assert.False(s.On(Sense.Sound));
        Assert.False(s.On(Sense.Clipboard));
        Assert.Equal(2, s.Off.Count);
        s = s.With(Sense.Sound, true);
        Assert.True(s.On(Sense.Sound));
        Assert.Equal([Sense.Clipboard], s.Off);
    }

    [Theory]
    [InlineData(22, 7, 21, false)]
    [InlineData(22, 7, 22, true)]
    [InlineData(22, 7, 3, true)]
    [InlineData(22, 7, 7, false)]
    [InlineData(9, 17, 12, true)]
    [InlineData(9, 17, 17, false)]
    [InlineData(9, 17, 8, false)]
    [InlineData(5, 5, 5, false)]
    public void Quiet_hours_may_run_past_midnight(int from, int to, int hour, bool quiet) =>
        Assert.Equal(quiet, new PetSettings { QuietHours = true, QuietFrom = from, QuietTo = to }.IsQuiet(hour));

    [Fact]
    public void Quiet_hours_switched_off_are_never_quiet() =>
        Assert.False(new PetSettings { QuietHours = false, QuietFrom = 0, QuietTo = 23 }.IsQuiet(12));

    [Fact]
    public void Saved_settings_read_back_the_same()
    {
        var s = new PetSettings
        {
            Size = 4, Opacity = 70, Screen = @"\\.\DISPLAY2", Liveliness = 1, QuietHours = true, QuietFrom = 23,
            QuietTo = 6, ShowClones = false, Drawer = false,
        }.With(Sense.MicAndCamera, false);
        var back = PetSettings.FromJson(s.ToJson());
        Assert.Equal(s with { Off = [] }, back with { Off = [] });
        Assert.Equal(s.Off, back.Off);
        Assert.Contains("micAndCamera", s.ToJson());
    }

    [Fact]
    public void Old_broken_or_odd_files_give_sane_settings()
    {
        Assert.Equal(new PetSettings().ToJson(), PetSettings.FromJson("{ nope").ToJson());
        var odd = PetSettings.FromJson("""{"size":99,"opacity":-5,"liveliness":12,"quietFrom":40,"screen":" ","someday":"x"}""");
        Assert.Equal(PetSettings.MaxSize, odd.Size);
        Assert.Equal(PetSettings.MinOpacity, odd.Opacity);
        Assert.Equal(PetSettings.MaxLiveliness, odd.Liveliness);
        Assert.Equal(23, odd.QuietFrom);
        Assert.Null(odd.Screen);
        Assert.True(odd.ShowHats); // missing: default
    }

    [Fact]
    public void Save_and_load_through_a_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"miniclawd-settings-{Guid.NewGuid():N}.json");
        try
        {
            Assert.Equal(new PetSettings().ToJson(), PetSettings.Load(path).ToJson()); // no file yet
            new PetSettings { Size = 5 }.Save(path);
            Assert.Equal(5, PetSettings.Load(path).Size);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---- Tuning ---------------------------------------------------------------------------------

    [Fact]
    public void Pc_reactions_dont_nag()
    {
        // Short reactions to the PC (not to you playing with him, or to Claude) each wait at least 10 s before
        // they can come again.
        string[] yours = ["pet.", "user.", "claude.", "mouse.wiggle"];
        foreach (var r in DefaultCatalogue.Create().Reactions)
        {
            var triggers = r.Triggers.Concat(r.AllOf).ToArray();
            if (triggers.Length == 0 || r.Duration is null || r.EndsOn.Count > 0 || r.ExtendOn.Count > 0) continue;
            if (triggers.All(t => yours.Any(t.StartsWith))) continue;
            Assert.True(r.Cooldown >= S(10), $"{r.Name} can repeat every {r.Cooldown.TotalSeconds} s");
        }
    }

    // ---- The brain: liveliness and quiet hours ------------------------------------------------

    private static PetBrain Brain(params Reaction[] reactions) => new(new Catalogue { Reactions = reactions }, T0, new Random(1));

    [Fact]
    public void Chill_doubles_up_cooldowns_lively_shortens_them()
    {
        Reaction R() => new("wave", "wave") { Triggers = ["w"], Priority = 10, Duration = S(1), Cooldown = S(10) };

        var normal = Brain(R());
        normal.Handle(At(0, "w"));
        normal.Tick(T0 + S(2));
        normal.Handle(At(12, "w"));
        Assert.Equal("wave", normal.Current?.Reaction.Name);

        var chill = Brain(R());
        chill.Liveliness = 0;
        chill.Handle(At(0, "w"));
        chill.Tick(T0 + S(2));
        chill.Handle(At(12, "w"));
        Assert.Null(chill.Current);

        var lively = Brain(R());
        lively.Liveliness = 4;
        lively.Handle(At(0, "w"));
        lively.Tick(T0 + S(2));
        lively.Handle(At(5, "w"));
        Assert.Equal("wave", lively.Current?.Reaction.Name);
    }

    [Fact]
    public void Liveliness_is_kept_in_range()
    {
        var brain = Brain();
        brain.Liveliness = 9;
        Assert.Equal(PetSettings.MaxLiveliness, brain.Liveliness);
        brain.Liveliness = -3;
        Assert.Equal(0, brain.Liveliness);
    }

    [Fact]
    public void Quiet_hours_let_the_pc_pass_but_not_you_claude_or_urgent_things()
    {
        var brain = Brain(
            new Reaction("whoa", "startle") { Triggers = ["window.maximized"], Priority = 30, Duration = S(1) },
            new Reaction("poked", "startle") { Triggers = ["pet.poked"], Priority = 40, Duration = S(1) },
            new Reaction("done", "celebrate") { Triggers = ["claude.done"], Priority = 50, Duration = S(1) },
            new Reaction("critical", "nervous") { Triggers = ["battery.critical"], Priority = 85, Duration = S(1) });
        brain.Quiet = true;

        brain.Handle(At(0, "window.maximized"));
        Assert.Null(brain.Current);
        Assert.Contains(brain.Log, l => l.Kind == LogKind.Skip && l.Text.Contains("quiet hours"));

        brain.Handle(At(1, "pet.poked"));
        Assert.Equal("poked", brain.Current?.Reaction.Name);
        brain.Tick(T0 + S(3));
        brain.Handle(At(3, "claude.done"));
        Assert.Equal("done", brain.Current?.Reaction.Name);
        brain.Tick(T0 + S(5));
        brain.Handle(At(5, "battery.critical"));
        Assert.Equal("critical", brain.Current?.Reaction.Name);
    }

    [Fact]
    public void Quiet_hours_keep_his_own_doings_calm()
    {
        var brain = Brain(
            new Reaction("juggle", Moves.Juggle) { Duration = S(1), Boredom = _ => 100 },
            new Reaction("read", Moves.Read) { Duration = S(1), Boredom = _ => 0.01 });
        brain.Quiet = true;
        for (var t = 0; t < 600; t += 2)
        {
            brain.Tick(T0 + S(t));
            if (brain.Current is { } c) Assert.Equal("read", c.Reaction.Name);
        }
        Assert.Contains(brain.Log, l => l.Kind == LogKind.Bored && l.Text.StartsWith("read"));
    }
}
