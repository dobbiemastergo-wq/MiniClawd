using MiniClawd.Brain;

namespace MiniClawd.Brain.Tests;

public class PetBrainTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 5, 14, 0, 0, TimeSpan.Zero);

    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    private static PetEvent At(double seconds, string type) => new(type, T0 + S(seconds));

    private static PetBrain Brain(params Reaction[] reactions) => Brain(new Catalogue { Reactions = reactions });

    private static PetBrain Brain(Catalogue catalogue) => new(catalogue, T0, new Random(1));

    // ---- Priority ---------------------------------------------------------------------------------

    [Fact]
    public void Higher_priority_interrupts_lower()
    {
        var brain = Brain(
            new Reaction("small", "hop") { Triggers = ["a"], Priority = 10, Duration = S(10) },
            new Reaction("big", "dance") { Triggers = ["b"], Priority = 50, Duration = S(10) });

        brain.Handle(At(0, "a"));
        brain.Handle(At(1, "b"));

        Assert.Equal("big", brain.Current?.Reaction.Name);
    }

    [Fact]
    public void Lower_or_equal_priority_does_not_interrupt()
    {
        var brain = Brain(
            new Reaction("big", "dance") { Triggers = ["b"], Priority = 50, Duration = S(10) },
            new Reaction("same", "hop") { Triggers = ["s"], Priority = 50, Duration = S(10) },
            new Reaction("small", "hop") { Triggers = ["a"], Priority = 10, Duration = S(10) });

        brain.Handle(At(0, "b"));
        brain.Handle(At(1, "a"));
        brain.Handle(At(2, "s"));

        Assert.Equal("big", brain.Current?.Reaction.Name);
        Assert.Contains(brain.Log, l => l.Kind == LogKind.Skip && l.Text.Contains("small"));
    }

    [Fact]
    public void Not_interruptible_blocks_even_higher_priority()
    {
        var brain = Brain(
            new Reaction("error", "nervous") { Triggers = ["e"], Priority = 90, Duration = S(3), Interruptible = false },
            new Reaction("grab", "held") { Triggers = ["g"], Priority = 100, Duration = S(3) });

        brain.Handle(At(0, "e"));
        brain.Handle(At(1, "g"));

        Assert.Equal("error", brain.Current?.Reaction.Name);
    }

    [Fact]
    public void Picks_the_highest_priority_reaction_for_an_event()
    {
        var brain = Brain(
            new Reaction("meh", "look") { Triggers = ["x"], Priority = 5, Duration = S(1) },
            new Reaction("wow", "celebrate") { Triggers = ["x"], Priority = 60, Duration = S(1) });

        brain.Handle(At(0, "x"));

        Assert.Equal("wow", brain.Current?.Reaction.Name);
    }

    // ---- Duration, endings ------------------------------------------------------------------------

    [Fact]
    public void Reaction_ends_after_its_duration()
    {
        var brain = Brain(new Reaction("hop", "hop") { Triggers = ["a"], Duration = S(2) });

        brain.Handle(At(0, "a"));
        brain.Tick(T0 + S(1.9));
        Assert.NotNull(brain.Current);

        brain.Tick(T0 + S(2));
        Assert.Null(brain.Current);
    }

    [Fact]
    public void EndsOn_event_ends_a_reaction_without_duration()
    {
        var brain = Brain(new Reaction("sleep", "sleep") { Triggers = ["user.idle"], EndsOn = ["user.back"] });

        brain.Handle(At(0, "user.idle"));
        brain.Tick(T0 + S(300));
        Assert.Equal("sleep", brain.Current?.Reaction.Name);

        brain.Handle(At(301, "user.back"));
        Assert.Null(brain.Current);
    }

    [Fact]
    public void Ending_event_can_start_the_next_reaction()
    {
        var brain = Brain(
            new Reaction("held", "held") { Triggers = ["grab"], EndsOn = ["poke"], Priority = 100, Interruptible = false },
            new Reaction("startle", "startle") { Triggers = ["poke"], Priority = 40, Duration = S(1) });

        brain.Handle(At(0, "grab"));
        brain.Handle(At(0.1, "poke"));

        Assert.Equal("startle", brain.Current?.Reaction.Name);
    }

    [Fact]
    public void Same_reaction_again_extends_it_and_keeps_its_id()
    {
        var brain = Brain(new Reaction("dance", "dance") { Triggers = ["beat"], Duration = S(4) });

        brain.Handle(At(0, "beat"));
        var id = brain.Current!.Id;
        brain.Handle(At(3, "beat"));

        Assert.Equal(id, brain.Current!.Id);
        Assert.Equal(T0 + S(7), brain.Current.Until);
    }

    // ---- Cooldowns --------------------------------------------------------------------------------

    [Fact]
    public void Reaction_cooldown_blocks_a_restart()
    {
        var brain = Brain(new Reaction("curious", "curious") { Triggers = ["w"], Duration = S(1), Cooldown = S(6) });

        brain.Handle(At(0, "w"));
        brain.Tick(T0 + S(1.5));
        brain.Handle(At(2, "w"));
        Assert.Null(brain.Current);

        brain.Handle(At(6, "w"));
        Assert.Equal("curious", brain.Current?.Reaction.Name);
    }

    [Fact]
    public void Cooling_reaction_falls_back_to_the_next_one()
    {
        var brain = Brain(
            new Reaction("big", "celebrate") { Triggers = ["x"], Priority = 60, Duration = S(1), Cooldown = S(30) },
            new Reaction("small", "look") { Triggers = ["x"], Priority = 10, Duration = S(1) });

        brain.Handle(At(0, "x"));
        brain.Tick(T0 + S(2));
        brain.Handle(At(3, "x"));

        Assert.Equal("small", brain.Current?.Reaction.Name);
    }

    [Fact]
    public void Event_type_cooldown_blocks_every_reaction_to_that_type()
    {
        var brain = Brain(new Catalogue
        {
            Reactions =
            [
                new Reaction("a", "happy") { Triggers = ["mouse.wiggle"], Priority = 20, Duration = S(1) },
                new Reaction("b", "look") { Triggers = ["mouse.wiggle"], Priority = 10, Duration = S(1) },
            ],
            EventCooldowns = new Dictionary<string, TimeSpan> { ["mouse.wiggle"] = S(20) },
        });

        brain.Handle(At(0, "mouse.wiggle"));
        brain.Tick(T0 + S(2));
        brain.Handle(At(5, "mouse.wiggle"));
        Assert.Null(brain.Current);

        brain.Handle(At(20, "mouse.wiggle"));
        Assert.Equal("a", brain.Current?.Reaction.Name);
    }

    // ---- Combos -----------------------------------------------------------------------------------

    private static PetBrain ComboBrain() => Brain(new Catalogue
    {
        ComboWindow = S(5),
        Reactions =
        [
            new Reaction("dance", "dance") { Triggers = ["audio.beat"], Priority = 35, Duration = S(4) },
            new Reaction("headbang", "headbang") { AllOf = ["audio.beat", "keyboard.fast"], Priority = 55, Duration = S(4) },
        ],
    });

    [Fact]
    public void Combo_fires_when_all_parts_are_recent()
    {
        var brain = ComboBrain();

        brain.Handle(At(0, "audio.beat"));
        Assert.Equal("dance", brain.Current?.Reaction.Name);

        brain.Handle(At(2, "keyboard.fast"));
        Assert.Equal("headbang", brain.Current?.Reaction.Name);
    }

    [Fact]
    public void Combo_does_not_fire_when_parts_are_too_far_apart()
    {
        var brain = ComboBrain();

        brain.Handle(At(0, "keyboard.fast"));
        brain.Handle(At(6, "audio.beat"));

        Assert.Equal("dance", brain.Current?.Reaction.Name);
    }

    [Fact]
    public void Combo_fires_from_either_part_arriving_last()
    {
        var brain = ComboBrain();

        brain.Handle(At(0, "keyboard.fast"));
        brain.Handle(At(4, "audio.beat"));

        Assert.Equal("headbang", brain.Current?.Reaction.Name);
    }

    // ---- Mood -------------------------------------------------------------------------------------

    [Fact]
    public void Mood_drifts_back_to_rest()
    {
        var mood = new Mood(14);
        mood.Nudge(new MoodNudge(Grumpiness: 0.8));
        Assert.Equal(0.9, mood.Grumpiness, 3);

        mood.Drift(Mood.DriftSeconds, 14);
        var expected = Mood.GrumpinessRest + (0.9 - Mood.GrumpinessRest) * Math.Exp(-1);
        Assert.Equal(expected, mood.Grumpiness, 3);

        mood.Drift(Mood.DriftSeconds * 20, 14);
        Assert.Equal(Mood.GrumpinessRest, mood.Grumpiness, 3);
    }

    [Fact]
    public void Energy_rests_low_late_at_night()
    {
        Assert.True(Mood.EnergyRest(3) < 0.25);
        Assert.True(Mood.EnergyRest(14) > 0.5);

        var mood = new Mood(14);
        mood.Drift(Mood.DriftSeconds * 20, 3);
        Assert.Equal(Variants.Sleepy, mood.Variant);
    }

    [Fact]
    public void Mood_stays_between_zero_and_one()
    {
        var mood = new Mood(14);
        mood.Nudge(new MoodNudge(Energy: 5, Happiness: -5));
        Assert.Equal(1, mood.Energy);
        Assert.Equal(0, mood.Happiness);
    }

    [Fact]
    public void Too_much_poking_makes_him_grumpy_and_picks_the_grumpy_variant()
    {
        var brain = Brain(new Catalogue
        {
            Reactions = [new Reaction("poked", "startle") { Triggers = ["pet.poked"], Duration = S(0.5), Variants = [Variants.Grumpy] }],
            MoodRules = [new MoodRule("pet.poked", new MoodNudge(Grumpiness: 0.15))],
        });

        brain.Handle(At(0, "pet.poked"));
        Assert.Equal(Variants.Normal, brain.Current?.Variant);

        for (var i = 1; i <= 4; i++)
        {
            brain.Tick(T0 + S(i));
            brain.Handle(At(i, "pet.poked"));
        }
        Assert.Equal(Variants.Grumpy, brain.Current?.Variant);
    }

    [Fact]
    public void Unsupported_variant_falls_back_to_normal()
    {
        var brain = Brain(new Reaction("x", "look") { Triggers = ["x"], Duration = S(1) });
        brain.Mood.Set(grumpiness: 1);

        brain.Handle(At(0, "x"));

        Assert.Equal(Variants.Normal, brain.Current?.Variant);
    }

    [Fact]
    public void Mood_rules_apply_even_when_he_does_not_react()
    {
        var brain = Brain(new Catalogue { MoodRules = [new MoodRule("claude.done", new MoodNudge(Happiness: 0.2))] });
        var before = brain.Mood.Happiness;

        brain.Handle(At(0, "claude.done"));

        Assert.Equal(before + 0.2, brain.Mood.Happiness, 3);
        Assert.Null(brain.Current);
    }

    // ---- Boredom ----------------------------------------------------------------------------------

    [Fact]
    public void Gets_bored_and_finds_something_to_do()
    {
        var brain = Brain(new Reaction("wander", "walk") { Duration = S(10), Boredom = _ => 1 });

        brain.Tick(T0 + S(30));

        Assert.Equal("wander", brain.Current?.Reaction.Name);
        Assert.Equal("bored", brain.Current?.Cause);
    }

    [Fact]
    public void Boredom_follows_mood()
    {
        var brain = Brain(
            new Reaction("nap", "sleep") { Duration = S(10), Boredom = m => m.Energy < 0.3 ? 1 : 0 },
            new Reaction("wander", "walk") { Duration = S(10), Boredom = m => m.Energy >= 0.3 ? 1 : 0 });
        brain.Mood.Set(energy: 0.1);

        brain.Tick(T0 + S(1));
        brain.Mood.Set(energy: 0.1);
        brain.Tick(T0 + S(30));

        Assert.Equal("nap", brain.Current?.Reaction.Name);
    }

    [Fact]
    public void Any_reaction_interrupts_boredom()
    {
        var brain = Brain(
            new Reaction("wander", "walk") { Duration = S(10), Boredom = _ => 1 },
            new Reaction("mouse", "happy") { Triggers = ["mouse.wiggle"], Priority = 10, Duration = S(1) });

        brain.Tick(T0 + S(30));
        brain.Handle(At(31, "mouse.wiggle"));

        Assert.Equal("mouse", brain.Current?.Reaction.Name);
    }

    // ---- Diary ------------------------------------------------------------------------------------

    [Fact]
    public void Log_keeps_only_the_latest_lines()
    {
        var brain = Brain();
        for (var i = 0; i < PetBrain.LogSize + 50; i++) brain.Handle(At(i * 0.01, "noise"));

        Assert.Equal(PetBrain.LogSize, brain.Log.Count);
    }

    // ---- The real catalogue -----------------------------------------------------------------------

    [Fact]
    public void Default_catalogue_is_consistent()
    {
        var catalogue = DefaultCatalogue.Create();

        Assert.Equal(catalogue.Reactions.Count, catalogue.Reactions.Select(r => r.Name).Distinct().Count());
        foreach (var r in catalogue.Reactions)
        {
            Assert.Contains(r.Move, Moves.All);
            Assert.InRange(r.Priority, 0, 100);
            Assert.True(r.Triggers.Count > 0 || r.AllOf.Count > 0 || r.Boredom is not null, $"{r.Name} can never start");
            Assert.True(r.Duration is not null || r.EndsOn.Count > 0, $"{r.Name} only ends by timing out");
            Assert.All(r.Variants, v => Assert.Contains(v, new[] { Variants.Grumpy, Variants.Nervous, Variants.Sleepy, Variants.Happy }));
            if (r.Then is { } then) Assert.Contains(catalogue.Reactions, x => x.Name == then);
        }
        Assert.Contains(catalogue.Reactions, r => r.IsCombo);
        Assert.Contains(catalogue.Reactions, r => r.Boredom is not null);
    }

    [Fact]
    public void Default_catalogue_error_beats_mouse_wiggle()
    {
        var brain = Brain(DefaultCatalogue.Create());

        brain.Handle(At(0, "mouse.wiggle"));
        brain.Handle(At(0.5, "claude.error"));
        brain.Handle(At(1, "claude.done"));

        Assert.Equal("oh no", brain.Current?.Reaction.Name);
    }

    // ---- Claude Code steps ------------------------------------------------------------------------

    [Fact]
    public void ExtendOn_keeps_a_reaction_going()
    {
        var brain = Brain(new Reaction("step", "read") { Triggers = ["go"], ExtendOn = ["more"], Duration = S(8) });

        brain.Handle(At(0, "go"));
        brain.Handle(At(6, "more"));
        brain.Tick(T0 + S(10));

        Assert.Equal("step", brain.Current?.Reaction.Name);
        brain.Tick(T0 + S(14.5));
        Assert.Null(brain.Current);
    }

    [Fact]
    public void Then_follows_when_a_reaction_times_out_but_not_when_it_is_ended()
    {
        var brain = Brain(
            new Reaction("step", "read") { Triggers = ["go"], EndsOn = ["stop"], Duration = S(5), Then = "after" },
            new Reaction("after", "think") { Duration = S(60) });

        brain.Handle(At(0, "go"));
        brain.Tick(T0 + S(6));
        Assert.Equal("after", brain.Current?.Reaction.Name);

        brain.Stop(T0 + S(7));
        brain.Handle(At(8, "go"));
        brain.Handle(At(9, "stop"));
        Assert.Null(brain.Current);
    }

    [Fact]
    public void Claude_steps_follow_each_other_and_end_in_a_celebration()
    {
        var brain = Brain(DefaultCatalogue.Create());

        brain.Handle(At(0, "claude.prompt"));
        Assert.Equal("thinking", brain.Current?.Reaction.Name);

        brain.Handle(At(1, "claude.tool.read"));
        Assert.Equal("reading files", brain.Current?.Reaction.Name);
        var reading = brain.Current!.Id;
        brain.Handle(At(2, "claude.tool.read.done"));
        brain.Handle(At(2.5, "claude.tool.read"));
        Assert.Equal(reading, brain.Current?.Id); // more reading: the same reaction, kept going

        brain.Handle(At(3, "claude.tool.edit"));
        Assert.Equal("editing", brain.Current?.Reaction.Name);
        Assert.False(brain.Current!.Reaction.Staged);

        brain.Tick(T0 + S(20)); // a long quiet spell: back to thinking
        Assert.Equal("thinking", brain.Current?.Reaction.Name);

        brain.Handle(At(21, "claude.done"));
        Assert.Equal("celebrate", brain.Current?.Reaction.Name);
    }

    [Fact]
    public void A_subagent_or_other_tool_ends_a_step_and_its_end_does_not_keep_the_old_step_going()
    {
        var brain = Brain(DefaultCatalogue.Create());

        brain.Handle(At(0, "claude.tool.web"));
        brain.Handle(At(4, "claude.tool.web.done"));
        brain.Handle(At(7, "claude.tool.other")); // Agent: a subagent starts
        Assert.Equal("thinking", brain.Current?.Reaction.Name);

        brain.Handle(At(7, "claude.tool.web"));
        brain.Handle(At(8, "claude.tool.other.done")); // not the same kind: no extension
        brain.Tick(T0 + S(15.5));
        Assert.Equal("thinking", brain.Current?.Reaction.Name);
    }

    [Fact]
    public void Claude_waiting_for_you_beats_a_step_and_your_answer_ends_it()
    {
        var brain = Brain(DefaultCatalogue.Create());

        brain.Handle(At(0, "claude.tool.command"));
        brain.Handle(At(1, "claude.waiting"));
        Assert.Equal("wave for attention", brain.Current?.Reaction.Name);

        brain.Handle(At(4, "claude.tool.command.done"));
        Assert.NotEqual("wave for attention", brain.Current?.Reaction.Name);
    }
}
