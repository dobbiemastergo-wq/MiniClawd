namespace MiniClawd.Brain;

/// <summary>The body's moves: what a <see cref="Reaction.Move"/> can be.</summary>
public static class Moves
{
    public const string Idle = "idle", Look = "look", Walk = "walk", Explore = "explore", Sit = "sit", Sleep = "sleep",
        Hop = "hop", Startle = "startle", Dizzy = "dizzy", Celebrate = "celebrate", Dance = "dance",
        Headbang = "headbang", Nervous = "nervous", Wave = "wave", Curious = "curious", Shy = "shy",
        Happy = "happy", Held = "held",
        // Idle activities with props, for when he's bored.
        Juggle = "juggle", Yoyo = "yoyo", Read = "read", Laptop = "laptop", Coffee = "coffee", Music = "music",
        Game = "game", Bubbles = "bubbles", Stretch = "stretch",
        // Claude Code at work.
        Think = "think", Hammer = "hammer", Magnify = "magnify", Binoculars = "binoculars", Squish = "squish",
        // The PC.
        Impatient = "impatient", Pose = "pose", Hot = "hot";

    public static readonly IReadOnlyList<string> All =
        [Idle, Look, Walk, Explore, Sit, Sleep, Hop, Startle, Dizzy, Celebrate, Dance, Headbang, Nervous, Wave,
         Curious, Shy, Happy, Held, Juggle, Yoyo, Read, Laptop, Coffee, Music, Game, Bubbles, Stretch,
         Think, Hammer, Magnify, Binoculars, Squish, Impatient, Pose, Hot];
}

/// <summary>
/// The reactions he knows. Event names follow docs/PLAN.md; the ones from later milestones (Claude
/// Code, sensors) can already be fired from the debug window's poke menu.
/// </summary>
public static class DefaultCatalogue
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>Events after which Claude isn't working on a step any more.</summary>
    private static readonly string[] ClaudeStops =
        ["claude.done", "claude.stopped", "claude.session.end", "claude.waiting", "claude.error"];

    /// <summary>A tool step: quick (no prop staging), kept alive by more of the same, then back to thinking.</summary>
    private static Reaction ClaudeStep(string name, string move, string trigger) => new(name, move)
    {
        // Only more of the same kind keeps it going; any other tool (a subagent too) ends it.
        Triggers = [trigger], Priority = 50, Duration = S(8), ExtendOn = [trigger + ".done"],
        EndsOn = [.. ClaudeStops, .. ClaudeTools.Where(t => t != trigger)], Then = "thinking", Staged = false,
    };

    /// <summary>Claude Code tool steps, by kind (see MiniClawd.Claude.HookEvents); "other" is any tool without its own look.</summary>
    public static readonly string[] ClaudeTools =
        ["claude.tool.read", "claude.tool.edit", "claude.tool.command", "claude.tool.search", "claude.tool.web", "claude.tool.other"];

    /// <summary>A step of each kind finished (PostToolUse).</summary>
    public static readonly string[] ClaudeToolsDone = [.. ClaudeTools.Select(t => t + ".done")];

    public static Catalogue Create() => new()
    {
        ComboWindow = S(5),

        Reactions =
        [
            // ---- His own body ------------------------------------------------------------------
            new("grabbed", Moves.Held)
            {
                Triggers = ["pet.grabbed"], EndsOn = ["pet.poked", "pet.thrown", "pet.dropped"],
                Priority = 100, Interruptible = false, MaxDuration = TimeSpan.FromMinutes(5),
            },
            new("poked", Moves.Startle)
            {
                Triggers = ["pet.poked"], Priority = 40, Duration = S(1.2),
                Variants = [Variants.Grumpy, Variants.Nervous],
            },
            new("dizzy", Moves.Dizzy)
            {
                Triggers = ["pet.crashed"], Priority = 50, Duration = S(2.2), Variants = [Variants.Grumpy],
            },

            // ---- You -----------------------------------------------------------------------------
            new("sleep", Moves.Sleep)
            {
                Triggers = ["user.idle"], EndsOn = ["user.back"], Priority = 25, MaxDuration = TimeSpan.FromHours(12),
            },
            new("wake up", Moves.Hop)
            {
                Triggers = ["user.back"], Priority = 60, Duration = S(1.2), Variants = [Variants.Sleepy],
            },
            new("play with the mouse", Moves.Happy)
            {
                Triggers = ["mouse.wiggle"], Priority = 10, Duration = S(2.5), Variants = [Variants.Grumpy],
            },
            new("hide", Moves.Shy)
            {
                Triggers = ["camera.on", "mic.on"], EndsOn = ["camera.off", "mic.off"], Priority = 60,
                MaxDuration = TimeSpan.FromHours(4),
            },

            // ---- Claude Code ------------------------------------------------------------------------
            // While Claude works, each tool step shows as a quick activity; between steps he thinks.
            // A step keeps going until another step, the end, or a long quiet spell (then he thinks).
            new("hello", Moves.Wave)
            {
                Triggers = ["claude.session.start"], Priority = 45, Duration = S(2.5), Cooldown = S(30),
                Variants = [Variants.Grumpy, Variants.Sleepy],
            },
            new("thinking", Moves.Think)
            {
                Triggers = ["claude.prompt", "claude.tool.other"], Priority = 48, Duration = S(90),
                ExtendOn = ClaudeToolsDone, EndsOn = ClaudeStops,
            },
            ClaudeStep("reading files", Moves.Read, "claude.tool.read"),
            ClaudeStep("editing", Moves.Hammer, "claude.tool.edit"),
            ClaudeStep("running a command", Moves.Laptop, "claude.tool.command"),
            ClaudeStep("searching files", Moves.Magnify, "claude.tool.search"),
            ClaudeStep("on the web", Moves.Binoculars, "claude.tool.web"),
            new("celebrate", Moves.Celebrate)
            {
                Triggers = ["claude.done"], Priority = 70, Duration = S(3),
                Variants = [Variants.Grumpy, Variants.Sleepy, Variants.Happy],
            },
            new("wave for attention", Moves.Wave)
            {
                Triggers = ["claude.waiting"], Priority = 80, Duration = S(8), EndsOn = ["claude.prompt", .. ClaudeToolsDone],
                Variants = [Variants.Grumpy, Variants.Sleepy],
            },
            new("oh no", Moves.Nervous)
            {
                Triggers = ["claude.error", "app.error", "app.crashed"], Priority = 90, Duration = S(2.5), Cooldown = S(10),
                Interruptible = false, Variants = [Variants.Grumpy, Variants.Nervous], Then = "thinking",
            },
            new("compacting", Moves.Squish)
            {
                Triggers = ["claude.compact"], EndsOn = ["claude.compact.done"], Priority = 60,
                MaxDuration = TimeSpan.FromMinutes(3),
            },

            // ---- The PC (M4-M6) ---------------------------------------------------------------------
            // Sound: headphones on while something plays, bobbing to the beat; now and then he dances to it.
            new("listening", Moves.Music)
            {
                Triggers = ["audio.playing", "audio.beat"], ExtendOn = ["audio.beat"], EndsOn = ["audio.stopped", "audio.muted"],
                Priority = 12, Duration = S(8), MaxDuration = TimeSpan.FromMinutes(30),
            },
            new("dance", Moves.Dance)
            {
                Triggers = ["audio.beat"], ExtendOn = ["audio.beat"], EndsOn = ["audio.stopped", "audio.muted"],
                Priority = 35, Duration = S(3), MaxDuration = S(25), Cooldown = S(120), Then = "listening",
                Variants = [Variants.Grumpy, Variants.Sleepy, Variants.Happy],
            },
            new("headbang", Moves.Headbang)
            {
                AllOf = ["audio.beat", "keyboard.fast"], Priority = 55, Duration = S(4), Cooldown = S(60),
            },
            new("too loud", Moves.Shy)
            {
                Triggers = ["audio.loud"], Priority = 25, Duration = S(1.5), Cooldown = S(60),
            },

            new("curious", Moves.Curious)
            {
                Triggers = ["window.opened", "app.launched", "clipboard.copied", "device.plugged"],
                Priority = 20, Duration = S(2), Cooldown = S(20), Variants = [Variants.Grumpy, Variants.Sleepy],
            },

            // Windows and apps. Mild and with long cooldowns: he notices, he doesn't nag (see PLAN risk 15).
            new("bye", Moves.Wave)
            {
                Triggers = ["app.closed"], Priority = 15, Duration = S(1.5), Cooldown = S(30),
                Variants = [Variants.Grumpy, Variants.Sleepy],
            },
            new("whoa", Moves.Startle)
            {
                Triggers = ["window.maximized"], Priority = 20, Duration = S(1.5), Cooldown = S(30),
                Variants = [Variants.Grumpy, Variants.Nervous],
            },
            new("neat", Moves.Happy)
            {
                Triggers = ["window.snapped"], Priority = 15, Duration = S(1.5), Cooldown = S(20), Variants = [Variants.Grumpy],
            },
            new("impatient", Moves.Impatient)
            {
                Triggers = ["app.hung", "cursor.busy"], EndsOn = ["app.responsive", "cursor.ready"], Priority = 30,
                MaxDuration = TimeSpan.FromMinutes(2), Variants = [Variants.Grumpy, Variants.Sleepy],
            },
            new("whoosh", Moves.Dizzy)
            {
                Triggers = ["desktop.switched"], Priority = 30, Duration = S(1.5), Cooldown = S(10),
            },
            new("peek", Moves.Look)
            {
                Triggers = ["shell.start", "shell.alttab", "shell.taskview", "desktop.added", "desktop.removed"],
                Priority = 10, Duration = S(1.5), Cooldown = S(30),
            },
            new("ding", Moves.Hop)
            {
                Triggers = ["notification.shown"], Priority = 25, Duration = S(1.2), Cooldown = S(30),
            },
            new("got it", Moves.Hop)
            {
                Triggers = ["file.downloaded"], Priority = 22, Duration = S(1.2), Cooldown = S(20),
            },
            new("nom", Moves.Happy)
            {
                Triggers = ["recycle.filled"], Priority = 15, Duration = S(1.5), Cooldown = S(30), Variants = [Variants.Grumpy],
            },
            // Load, heat and the network.
            new("too hot", Moves.Hot)
            {
                Triggers = ["cpu.high", "gpu.high", "gpu.hot"], EndsOn = ["cpu.normal", "gpu.normal", "gpu.cool"],
                Priority = 18, MaxDuration = S(60), Cooldown = TimeSpan.FromMinutes(5), Variants = [Variants.Grumpy, Variants.Nervous],
            },
            new("squeezed", Moves.Squish)
            {
                Triggers = ["memory.high"], Priority = 20, Duration = S(3), Cooldown = TimeSpan.FromMinutes(10),
            },
            new("offline", Moves.Nervous)
            {
                Triggers = ["network.lost"], EndsOn = ["network.back"], Priority = 30, MaxDuration = S(90), Cooldown = S(60),
                Variants = [Variants.Grumpy, Variants.Nervous],
            },
            new("online again", Moves.Happy)
            {
                Triggers = ["network.back"], Priority = 20, Duration = S(1.5), Cooldown = S(60), Variants = [Variants.Grumpy],
            },
            new("big download", Moves.Coffee)
            {
                Triggers = ["network.download.big"], EndsOn = ["network.download.done"], Priority = 14,
                MaxDuration = TimeSpan.FromMinutes(2), Cooldown = TimeSpan.FromMinutes(10),
            },

            // Devices and power.
            new("game on", Moves.Game)
            {
                Triggers = ["device.controller.plugged"], Priority = 30, Duration = S(4), Cooldown = S(30),
            },
            new("headphones on", Moves.Music)
            {
                Triggers = ["device.headphones.plugged"], Priority = 25, Duration = S(4), Cooldown = S(30),
            },
            new("unplugged", Moves.Wave)
            {
                Triggers = ["device.unplugged"], Priority = 15, Duration = S(1.5), Cooldown = S(20),
                Variants = [Variants.Grumpy, Variants.Sleepy],
            },
            new("charging", Moves.Happy)
            {
                Triggers = ["power.plugged"], Priority = 20, Duration = S(1.5), Cooldown = S(30),
            },
            new("on battery", Moves.Nervous)
            {
                Triggers = ["power.unplugged"], Priority = 20, Duration = S(1.5), Cooldown = S(30),
            },
            new("low battery", Moves.Sit)
            {
                Triggers = ["battery.low"], Priority = 25, Duration = S(5), Cooldown = TimeSpan.FromMinutes(10),
                Variants = [Variants.Sleepy],
            },
            new("battery critical", Moves.Nervous)
            {
                Triggers = ["battery.critical"], Priority = 45, Duration = S(3), Cooldown = TimeSpan.FromMinutes(5),
            },
            new("fully charged", Moves.Celebrate)
            {
                Triggers = ["battery.full"], Priority = 20, Duration = S(2), Cooldown = TimeSpan.FromHours(1),
            },

            // The system and the clock.
            new("asleep while you're away", Moves.Sleep)
            {
                Triggers = ["system.lock", "system.sleep"], EndsOn = ["system.unlock", "system.wake"], Priority = 70,
                MaxDuration = TimeSpan.FromHours(12),
            },
            new("welcome back", Moves.Wave)
            {
                Triggers = ["system.unlock"], Priority = 40, Duration = S(2), Cooldown = S(30), Variants = [Variants.Sleepy, Variants.Grumpy],
            },
            new("morning stretch", Moves.Stretch)
            {
                Triggers = ["system.wake", "time.morning"], Priority = 40, Duration = S(2.6), Cooldown = TimeSpan.FromMinutes(10),
                Then = "welcome back",
            },
            new("new screen", Moves.Dizzy)
            {
                Triggers = ["display.changed"], Priority = 20, Duration = S(1.5), Cooldown = S(30),
            },
            new("lights out", Moves.Startle)
            {
                Triggers = ["theme.dark"], Priority = 20, Duration = S(1.5), Cooldown = S(30),
            },
            new("too bright", Moves.Shy)
            {
                Triggers = ["theme.light"], Priority = 20, Duration = S(1.5), Cooldown = S(30),
            },
            new("update waiting", Moves.Impatient)
            {
                Triggers = ["system.update.pending"], Priority = 15, Duration = S(4), Cooldown = TimeSpan.FromHours(6),
            },
            new("weekend!", Moves.Celebrate)
            {
                Triggers = ["time.weekend"], Priority = 35, Duration = S(3), Cooldown = TimeSpan.FromHours(6),
                Variants = [Variants.Sleepy, Variants.Happy],
            },
            new("yawn", Moves.Sit)
            {
                Triggers = ["time.late"], Priority = 20, Duration = S(4), Cooldown = TimeSpan.FromMinutes(45), Variants = [Variants.Sleepy],
            },
            new("take a break", Moves.Coffee)
            {
                Triggers = ["user.streak"], Priority = 30, Duration = S(8), Cooldown = TimeSpan.FromMinutes(30),
            },

            new("bye trash", Moves.Wave)
            {
                Triggers = ["recycle.emptied"], Priority = 25, Duration = S(2), Cooldown = S(30),
                Variants = [Variants.Grumpy, Variants.Sleepy],
            },

            // Mouse and keyboard (counts and shortcuts only).
            new("rage", Moves.Startle)
            {
                Triggers = ["mouse.rageclick"], Priority = 35, Duration = S(1.5), Cooldown = S(20),
                Variants = [Variants.Grumpy, Variants.Nervous],
            },
            new("scroll dizzy", Moves.Dizzy)
            {
                Triggers = ["mouse.scroll.fast"], Priority = 15, Duration = S(2.5), Cooldown = S(40),
            },
            new("type along", Moves.Laptop)
            {
                Triggers = ["keyboard.fast"], ExtendOn = ["keyboard.fast"], Priority = 22, Duration = S(4), Cooldown = S(30),
                Staged = false,
            },
            new("sent!", Moves.Hop)
            {
                AllOf = ["keyboard.fast", "keyboard.enter"], Priority = 26, Duration = S(1.2), Cooldown = S(15),
            },
            new("wince", Moves.Shy)
            {
                Triggers = ["keyboard.backspace.spam", "shortcut.undo.spam"], Priority = 30, Duration = S(1.8), Cooldown = S(20),
            },
            new("caps!", Moves.Startle)
            {
                Triggers = ["keyboard.capslock.on"], Priority = 25, Duration = S(1.5), Cooldown = S(30),
                Variants = [Variants.Grumpy, Variants.Nervous],
            },
            new("thumbs up", Moves.Happy)
            {
                Triggers = ["shortcut.save"], Priority = 15, Duration = S(1.5), Cooldown = S(60), Variants = [Variants.Grumpy],
            },
            new("pose", Moves.Pose)
            {
                Triggers = ["shortcut.screenshot"], Priority = 40, Duration = S(2), Cooldown = S(30),
            },

            // ---- Boredom: what he does when nothing happens -------------------------------------------
            new("wander", Moves.Walk) { Duration = S(10), Boredom = m => 0.15 + 0.35 * m.Energy },
            new("explore an edge", Moves.Explore) { Duration = S(10), Boredom = m => 0.04 + 0.08 * m.Energy },
            new("sit", Moves.Sit) { Duration = S(4), DurationSpread = S(8), Boredom = _ => 0.2 },
            new("look around", Moves.Look) { Duration = S(3), DurationSpread = S(3), Boredom = _ => 0.2 },
            new("hop", Moves.Hop) { Duration = S(1.2), Boredom = m => 0.03 + 0.07 * m.Energy * m.Happiness * 2 },
            new("nap", Moves.Sleep)
            {
                Duration = S(20), DurationSpread = S(25), Boredom = m => Math.Max(0, 0.4 - m.Energy) * 1.2,
            },
            new("juggle", Moves.Juggle) { Duration = S(6), DurationSpread = S(5), Boredom = m => 0.04 + 0.08 * m.Energy },
            new("yo-yo", Moves.Yoyo) { Duration = S(5), DurationSpread = S(4), Boredom = m => 0.03 + 0.06 * m.Energy },
            new("read a book", Moves.Read) { Duration = S(12), DurationSpread = S(15), Boredom = m => 0.08 + 0.04 * (1 - m.Energy) },
            new("on his laptop", Moves.Laptop) { Duration = S(12), DurationSpread = S(18), Boredom = _ => 0.09 },
            new("coffee break", Moves.Coffee) { Duration = S(9), DurationSpread = S(8), Boredom = m => 0.05 + 0.08 * (1 - m.Energy) },
            new("listen to music", Moves.Music) { Duration = S(10), DurationSpread = S(10), Boredom = m => 0.06 + 0.06 * m.Happiness },
            new("play a game", Moves.Game) { Duration = S(10), DurationSpread = S(10), Boredom = _ => 0.07 },
            new("blow bubbles", Moves.Bubbles) { Duration = S(6), DurationSpread = S(5), Boredom = m => 0.04 + 0.06 * m.Happiness },
            new("stretch", Moves.Stretch) { Duration = S(2.6), Boredom = _ => 0.06 },
        ],

        MoodRules =
        [
            new("pet.poked", new(Happiness: -0.02, Grumpiness: 0.15)),
            new("pet.grabbed", new(Nervousness: 0.02)),
            new("pet.thrown", new(Happiness: 0.06, Nervousness: 0.04)),
            new("pet.crashed", new(Nervousness: 0.08, Grumpiness: 0.06)),
            new("pet.fell", new(Nervousness: 0.05)),
            new("user.back", new(Energy: 0.05)),
            new("mouse.wiggle", new(Happiness: 0.03)),
            new("claude.done", new(Happiness: 0.15, Nervousness: -0.1, Grumpiness: -0.05)),
            new("claude.waiting", new(Nervousness: 0.03)),
            new("claude.prompt", new(Energy: 0.02)),
            new("claude.error", new(Happiness: -0.05, Nervousness: 0.15)),
            new("app.error", new(Happiness: -0.05, Nervousness: 0.15)),
            new("app.crashed", new(Happiness: -0.05, Nervousness: 0.2)),
            new("audio.playing", new(Energy: 0.03, Happiness: 0.04)),
            new("keyboard.fast", new(Energy: 0.005)),
            new("app.hung", new(Grumpiness: 0.06)),
            new("mouse.rageclick", new(Nervousness: 0.05, Grumpiness: 0.08)),
            new("keyboard.backspace.spam", new(Nervousness: 0.03)),
            new("shortcut.save", new(Happiness: 0.03)),
            new("window.snapped", new(Happiness: 0.02)),
            new("network.lost", new(Nervousness: 0.05)),
            new("gpu.hot", new(Nervousness: 0.02, Grumpiness: 0.02)),
            new("battery.critical", new(Nervousness: 0.1)),
            new("time.weekend", new(Happiness: 0.1)),
            new("user.streak", new(Energy: -0.05)),
            new("system.wake", new(Energy: 0.05)),
        ],

        EventCooldowns = new Dictionary<string, TimeSpan>
        {
            ["mouse.wiggle"] = S(20),
            ["window.opened"] = S(4),
            ["clipboard.copied"] = S(4),
            ["app.launched"] = S(4),
        },
    };
}
