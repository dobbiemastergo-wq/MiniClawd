# Mini Clawd: full build plan

A tiny pixel crab that lives on your Windows desktop. You can drag and throw him, and he reacts (with no speech, only animations, props and effects) to everything happening on your PC and to everything Claude Code is doing.

---

## 1. Goals

- **Feels alive:** always doing *something* small, never frozen, never hyperactive.
- **Draggable like the in-app Clawd:** grab anywhere, legs wiggle, drop and land.
- **Reacts to everything:** windows, mouse, keyboard actions, sound, hardware, devices, files, time, and Claude Code.
- **Never talks:** every reaction is visual.
- **Private:** everything runs on this PC. No keylogging, no saved screenshots, nothing sent to the internet.
- **Light:** you shouldn't notice him in Task Manager or in games.

## 2. Key decisions (recommended)

| Decision | Choice | Why |
|---|---|---|
| Language | **C# on .NET 10** (`net10.0-windows`) | Native Windows; the best access to window, mouse, keyboard, audio and device events. .NET 9 is out of support, so .NET 10 (LTS). |
| Pet window | **Layered window with per-pixel transparency** (`UpdateLayeredWindow`) | The classic desktop-pet technique: clicks pass through the see-through parts on their own, it's very cheap to draw, and it's always on top. |
| Settings window | **WinForms** (decided in M8) | The app is already WinForms; a second UI framework (WPF) would only add size. Laid out in 96-dpi pixels and scaled to the screen. |
| Art | **Original pixel sprites, drawn as text grids** in `art/` (one character = one pixel colour, embedded into the app) | Easy to tweak, and props (hats, glasses…) are layers on top of the body. |
| Look | **Clawd-style, not a generic crab:** blocky terracotta body, little arms sticking out the sides, two tall dark eyes, four short legs | That's the character he's a fan tribute to. Every pixel is drawn by us at our own resolution; nothing is traced or copied from Anthropic artwork. |
| AI | **None** (decided after M7) | He reacts to the sensors and Claude Code only. No local model, no reading window text, no screen glances: lighter, simpler and more private. |
| Claude link | **Claude Code hooks** → Windows' own `curl.exe`, run in the background, forwards each event to the pet over `127.0.0.1` | Official, live, and works in the desktop Code tab, the terminal and VS Code. |

Target PC: a recent Windows 11 desktop with an AMD RDNA 4 GPU (16 GB). Building needs the **.NET 10 SDK** (`winget install Microsoft.DotNet.SDK.10`); `global.json` pins it and the repo's `nuget.config` points at nuget.org, so a fresh machine restores without extra setup.

## 3. How it fits together

```
 ┌──────────── Sensors ────────────┐      ┌──── Claude bridge ────┐
 │ windows · mouse · keyboard      │      │ Claude Code hooks →    │
 │ audio · mic/cam · clipboard     │      │ curl.exe (async) → HTTP│
 │ files · notifications · hardware│      └──────────┬─────────────┘
 │ network · devices · system/time │                 │
 └───────────────┬─────────────────┘                 │
                 ▼                                   ▼
            ┌─────────────── Event bus ────────────────┐
            └────────────────────┬─────────────────────┘
                                 ▼
                       ┌──────────────────┐
                       │      Brain        │
                       │ priority · mood  │
                       │ cooldown · combos│
                       └────────┬─────────┘
                                ▼
                    ┌──────── Body ─────────┐
                    │ animation · props ·   │
                    │ physics · drag · fx   │
                    └───────────────────────┘
```

- **Sensors** turn Windows activity into small events, e.g. `window.maximized`, `audio.beat`, `clipboard.copied(image)`.
- **Claude bridge** turns Claude Code hooks into events like `claude.tool(Edit)` or `claude.done`.
- **Brain** picks one reaction at a time: it weighs priority, cooldowns and mood, and spots combos.
- **Body** plays it: sprite animation, props, particles, movement and physics.

### Project layout

```
MiniClawd/
  MiniClawd.sln
  src/
    MiniClawd.App/          app entry, tray icon, settings window
    MiniClawd.Body/         layered window, sprites, animator, physics, drag
    MiniClawd.Brain/        event bus, reactions, priority, mood, cooldowns
    MiniClawd.Sensors/      one class per sensor (Win32 / WinRT)
    MiniClawd.Claude/       local HTTP listener, hook parsing, sessions, settings editor
  tests/
    MiniClawd.Brain.Tests/  brain + classifier rules
  art/                      sprite grids, palettes
```

## 4. The body

### Sprites and animation
- Canvas 22×18 sprite pixels (body 16×10), drawn as a part sheet in `art/sprites/clawd.txt`, with room around it for props (`art/sprites/props.txt`, placed by sheet coordinates): body, arm poses (out, up, down) and leg poses (stand, walk, dangle, tuck, splay) are layered per frame. Scaled by a whole number: Small/Medium/Large = 2/3/4 screen pixels per sprite pixel at 100% display scaling, times the monitor's DPI.
- **Animation states:** idle, blink, look around, hop, walk, run, sit, sleep, held (dangling), falling, land/squish, dance, panic, celebrate, typing, peek.
- **Prop layers:** headphones, sunglasses, hard hat, reading glasses, magnifying glass, binoculars, pencil/hammer, mini terminal, popcorn, coffee, pajama cap, wizard hat (Opus), headband (Sonnet), etc.
- **Effects:** sweat drop, hearts, confetti, sparkles, "zzz", thought dots, camera flash, dust puffs on landing.
- Eyes are a separate layer, so they can follow the cursor during any animation. Eye styles: open, blink, closed, wide, happy (^ ^), dizzy (x x).
- Arms can differ per side (one-arm wave, sipping coffee). Juggling balls and the yo-yo are drawn in code because they move every frame.
- **Activities with props are staged**, the way the in-app Clawd opens its laptop (studied from your screen recording; every pixel here is our own): a short wind-up, the prop appears in his raised hand with a puff (the laptop folded, then opening), it goes down beside him, he turns three-quarters and sits to use it, and at the end the same steps run backwards before he does anything else. Props in these scenes are thin side-view drawings next to him rather than blocks in front of him.
- **Three-quarter view:** a narrower front face, a darker side face, eyes moved forward, one front arm (reach, two typing poses, lifted to his face) and the back legs in the side colour. Drawn facing left and mirrored to face right; he turns toward the side with room for the laptop.

### Dragging (like the in-app Clawd)
- Grab anywhere on his body; he follows the cursor exactly.
- While held: legs swing on simple physics and he tilts toward the direction of movement. Each leg tip is a small pendulum hanging from its hip, so the legs trail behind when you swing him, hang straight down when he tilts, and kick a little now and then. They keep swinging while he flies.
- On release: falls, lands on whatever is under him, squishes and shakes off.
- **Throwing:** the release speed comes from the last ~100 ms of drag; he flies and bounces off screen edges.
- The in-app Clawd can't be studied with screenshots: the Claude app never lets Claude capture or control its own window. The drag feel is tuned from your feedback instead: the grab point stays exactly under the cursor, he swings around it on an under-damped spring (so he overshoots and wobbles a little), legs kick, arms go up, eyes go wide. A click without moving is a "poke": a startled little hop.

### Physics and the world
- Gravity, velocity, bounce and friction.
- **Platforms:** the top edges of visible windows (only the parts not covered by other windows), the taskbar and the screen edges.
- Multi-monitor and per-monitor DPI support.
- If the window under him moves he rides along; if it closes or minimizes he falls.
- Only normal app windows count (what Alt-Tab shows): tool windows, overlays (click-through), cloaked windows (other virtual desktops) and edges too close to a monitor's top (maximized windows) are skipped.
- Since M2 the brain decides what he does; the body only plays moves (walk, sit, dance, juggle…) and reports what happens to it (`pet.grabbed`, `pet.poked`, `pet.thrown`, `pet.dropped`, `pet.landed`, `pet.crashed` after two or more bounces, `pet.fell`). A poke leaves him where he stood; the brain decides whether he hops or huffs.

### His drawer (M7, after M6)
Decided with you: a little drawer at the side of the screen where he can be put away, and whose inside you decorate.
- **Where:** the right screen edge, low (just above the taskbar), on the monitor furthest right. Normally invisible: when the mouse touches the edge there, a small drawer front with a handle slides a few pixels out.
- **Open and close:** pull the handle (drag it left, or click it) and the drawer slides out, showing his room inside, seen from above the front like looking into an open drawer: back wall, floor, furniture. Push it back (or click away) to close it.
- **Put him away:** drag him over the drawer and let go: he drops in and it slides shut. **Take him out:** open it and drag him out, or double-click the handle and he climbs out.
- **He lives inside:** while put away, his brain keeps going with calm reactions (sleeping in bed, reading, dancing to music, thinking while Claude works), seen whenever you open the drawer. Closed, nothing is drawn (near-zero CPU). When something needs you (Claude waiting for your answer) the closed drawer rattles a little.
- **Decorating, everything unlocked:** with the drawer open, a brush button opens a tray of furniture (bed, lamp, rug, plant, bookshelf, desk with a tiny laptop, beanbag, TV, aquarium, posters, string lights, a window with a view…), wallpapers and floors. Drag items in to place them, drag them out to remove, right-click to flip. He uses what's there: sleeps in the bed, reads by the shelf, sits on the beanbag, watches the fish. All art original.
- **Saved** as a small layout file in `%APPDATA%\MiniClawd\home.json` (item names and positions only).

#### How it's built (M7)
- `DrawerWindow` is one more layered, topmost, click-through-where-empty window, driven by his window's frame clock. Its corner is the right-most screen's right edge and work-area bottom. The cursor touching the edge there makes it peek (a 4 px band); pulling or clicking the handle opens it; a click anywhere else (read with `GetAsyncKeyState`, no hook) closes it. Carrying him near the edge opens it by itself so you can drop him in.
- The room is 96 × 46 sprite pixels: wall above, floor below, his feet on line 40. It's painted once at 1× (wallpaper pattern, floor pattern, then wall items, rugs and floor items) and redrawn only when something changes; at night the window shows a dark sky.
- Inside, his body runs in **room mode**: `World.Room` replaces the screens, and the floor and the tops of the bed, beanbag, desk and aquarium replace the windows as things to stand on (furniture has negative ids, so nothing tries to follow it as a window). The same physics, walking, sleeping and props work in there. `ClawdPainter` draws him into either window.
- When the brain picks a move some furniture is for (bed → sleep, bookshelf → read, beanbag → music and sit, desk → laptop, TV → game, aquarium → look and curious), he pops over to it in a puff.
- While the drawer is shut nothing of him is updated or drawn; the clock stays at 10 fps only to notice the mouse at the edge. Claude waiting, or anything with priority 80 or more, makes the shut drawer rattle.
- Furniture is original pixel art in `art/sprites/home.txt` ("@id" blocks); wallpapers and floors are small patterns in code. The drawer is saved to `%APPDATA%\MiniClawd\home.json`: wallpaper, floor, each item's id, position and flip, and whether he was inside (he starts there next time). Unknown items in an old file are dropped.
- Tray menu: "Put him in his drawer" / "Take him out of his drawer". "Bring him back" also takes him out.

### Performance budget
- Held or flying: the monitor's refresh rate (capped at 144 fps), from a high-resolution frame clock on its own thread (WinForms timers top out around 64 Hz). Walking, landing, settling: 30 fps. Calm or asleep: 10 fps. Hidden: 0 fps. (`MINICLAWD_FPS_LOG=<file>` logs the real frame rate.)
- Idle CPU under 1%, RAM ~60–100 MB.
- Frames are only drawn when something changed; identical idle frames are skipped. Dragging redraws on mouse movement, capped at ~120 fps.
- Hidden (0 fps) whenever Windows reports a full-screen app (game, video, presentation); full game handling with input hooks is M4.

## 5. The brain

- **Event bus:** every sensor publishes typed events with a timestamp.
- **Reaction catalogue:** each reaction declares its triggers, priority (0–100), cooldown, duration and whether it can be interrupted.
- **Priority:** an error dialog (90) beats a mouse wiggle (10). Higher-priority events interrupt lower ones.
- **Cooldowns:** per reaction and per event type, so he doesn't react to every click.
- **Mood** (slowly drifting values): energy, happiness, nervousness, grumpiness.
  - Many errors → nervous. Late night → low energy. Too much poking → grumpy. Music and celebrations → happy.
  - Mood picks *which version* of a reaction plays (e.g. a grumpy celebration is a half-hearted clap).
- **Combos:** music + fast typing → headbanging while hammering. Claude editing + you idle → he supervises with a hard hat.
- **Boredom:** when nothing happens, he makes up his own things to do: wander, explore window edges, sit, look around, hop, nap, and idle activities with props: juggling, yo-yo, reading a book, chilling on his laptop, a coffee break, listening to music on headphones, a handheld game, blowing bubbles, stretching. Mood weighs the pick (tired → nap, coffee, reading; energetic → wander, juggle, yo-yo; happy → music, bubbles).
- **Debug window:** a live list of events and the brain's choices (hidden; open it from the tray). Essential for tuning. It also shows what he's doing and why, has sliders to set his mood, a Stop button, the poke menu, and a Do menu that starts any reaction on the spot.

### How it's built (M2)
- `PetBrain` in `MiniClawd.Brain` (pure .NET, unit-tested) handles one event at a time on the pet's UI thread; sensors publish on the `EventBus` from any thread and the pet window queues them.
- A **reaction** has triggers (or a combo: `AllOf` event types seen within 5 s), priority 0–100, a cooldown, a duration (or `EndsOn` events, e.g. sleep ends on `user.back`), interruptible yes/no, and the mood variants it has. The same reaction firing again while it plays extends it (music keeps playing → he keeps dancing).
- **Cooldowns:** per reaction (from when it started) and per event type (from when that type last started a reaction).
- **Mood rules** push mood on every event, even when he doesn't react. Mood drifts back to rest with a 3-minute time constant; energy's rest level follows the clock (low from 23:00 to 06:00).
- **Variants:** grumpy (grumpiness > 0.6), nervous (> 0.6), sleepy (energy < 0.25), happy (> 0.7), else normal. About five quick pokes make him grumpy: he huffs instead of hopping.
- **You idle:** after 2 minutes without input the pet publishes `user.idle` (he falls asleep), then `user.back` (he wakes with a hop). Only the time since the last input is read.
- Event names for later milestones (`claude.done`, `audio.beat`, `keyboard.fast`, `camera.on`, …) are already in the catalogue, so every reaction can be tried from the poke menu now.

## 6. Claude reactions

### How
- Add hooks to Claude Code's user settings (`~/.claude/settings.json`). **Shown to you and approved before changing.**
- **Decided in M3:** no `clawd-hook.exe` helper. Each hook runs Windows' own `C:\Windows\System32\curl.exe` directly (exec form with `args`, no shell) with `"async": true`, posting the hook JSON to `http://127.0.0.1:47321/hook`. Async hooks never block Claude, and a failed async hook shows nothing, so a closed pet costs nothing. (An `http` hook type exists, but it can't be async, so a stopped pet would make Claude wait.)
- The listener answers `204` at once, is loopback only, and reads just `hook_event_name`, `session_id`, `agent_id`, `tool_name`, `model`/`to_model`, `notification_type`, `is_interrupt`. Prompts, tool input and tool output are never read or kept.
- Events used: SessionStart, SessionEnd, UserPromptSubmit, PreToolUse, PostToolUse, PostToolUseFailure, PermissionRequest, Notification (permission/input prompts only), Stop, StopFailure, SubagentStart, SubagentStop, PreCompact, PostCompact, PostModelSwitch (checked against the Claude Code hooks docs, Dec 2026).
- Model name: SessionStart's optional `model`, PostModelSwitch's `to_model`; when neither came, the last `"model":"claude-…"` near the end of the session transcript (nothing else from it is used).
- Tray → Claude Code → Connect and Disconnect both show the whole new settings file before writing, and write only if nothing else changed it meanwhile. Each write first backs up the file as it was as `settings.json.before-miniclawd`. Disconnect removes exactly his entries and leaves yours; entries of an unexpected shape are left alone. The file is written back as standard JSON, so the dialog warns when comments or custom spacing would go.
- **Decided after v1.0 (code review):** the listener only takes Claude Code's own hooks, never a web page. It needs `Content-Type: application/json` (a page can't send that cross-site without a preflight, which gets a 404), refuses any `Origin` or `Sec-Fetch-*` header (every browser request has them), and needs `Host: 127.0.0.1:47321` exactly (no DNS rebinding). The transcript path from a hook call is opened only if it's a plain local `.jsonl` path inside `~/.claude/projects` (or `CLAUDE_CONFIG_DIR/projects`): never a network share or device path, so a fake hook can't make Windows connect anywhere.
- He follows the session you last sent a prompt in; other running sessions are buddies (max 4), its subagents clones (max 5). A session silent for 30 min is forgotten.

### Reactions
| Claude is… | He… |
|---|---|
| Thinking | Thought bubble with spinning dots |
| Reading files | Reading glasses + tiny book |
| Editing / writing | Pencil or hammer, scribbling |
| Running commands | Typing on a mini terminal |
| Searching files | Magnifying glass, scanning |
| Searching or reading the web | Binoculars / spinning globe |
| Starting subagents | Mini clones pop out and follow him; they vanish when done |
| Waiting for your permission | Waves at you, taps his foot |
| A step failed | Sweat drop, shakes it off |
| Finished | Dance + confetti |
| Compacting | Squished flat, pops back |

- **A look per model:** Opus = wizard hat, slow and deliberate; Sonnet = headband, quick and snappy; Haiku and Fable get their own.
- **Several sessions:** one tiny buddy crab per running session.

**How it's built (M3):** each Claude step is a quick reaction (`Staged = false`): the prop pops in with a puff instead of the fetch-and-put-away staging of idle activities. A step keeps going while more of the same arrives (`ExtendOn` claude.tool.done), a different tool ends it, and after 8 s of quiet it hands over to thinking (`Then`). Editing is a hammer on a nail (no pencil), commands are his laptop, thinking is "..." dots. Buddies and clones are small click-through layered windows that wait on the ground while he's carried and pop in and out with a puff. **Clones** (subagents) are two sizes smaller, pale and shimmering, and trail close behind him like ducklings (the side away from where he last moved). **Buddies** (other sessions) are one size smaller, stand a step apart on his right, wear their model's hat, show their session's state (laptop = working, looking up = thinking, waving = waiting, cheering = done), potter about when their session is quiet and glance over at him now and then. Only a step of the same kind keeps a step going (`claude.tool.<kind>.done`); any other tool, a subagent too, ends it. Until you send a prompt, he follows the most recently active session; after that, the one you last prompted. `MINICLAWD_DIARY_LOG=<file>` logs his decisions and each hook's event and tool (never content).
- **Limit:** only Claude Code has hooks. For the regular Chat tab or claude.ai he only knows Claude is the active window.

## 7. Sensors

| Area | What he notices | Windows API |
|---|---|---|
| Windows | open, close, focus, minimize, maximize, move, resize, snap | `SetWinEventHook` (foreground, create/destroy, location, min/max, move-size), DWM frame bounds |
| Apps | launch, close, crash, "Not Responding" | WinEvents + process info, `IsHungAppWindow` |
| Shell | Alt-Tab, Start menu, Task View | foreground window class / process |
| Virtual desktops | desktop switch | no public event: inferred from foreground changes + `IVirtualDesktopManager` (**risk**) |
| Fullscreen | game or video fullscreen | `SHQueryUserNotificationState` |
| Mouse | movement, speed, clicks, scroll, drag-select | `WH_MOUSE_LL` hook |
| Cursor shape | loading spinner, text cursor, resize | `GetCursorInfo` |
| Keyboard | typing speed, Enter, Backspace spam, Caps Lock, Ctrl+C/V/Z/S, screenshots | `WH_KEYBOARD_LL`, **counts and shortcuts only, keys never stored** |
| Clipboard | copied text / image / files (type only) | `AddClipboardFormatListener` |
| Files | new downloads, desktop changes, Recycle Bin filled/emptied | `FileSystemWatcher`, `SHQueryRecycleBin` |
| Notifications | a Windows notification arrives | the shell un-hiding its notification window (see M5 below) |
| Sound | live level + **beat detection**, volume, mute | WASAPI loopback (NAudio), endpoint volume |
| Mic / camera | in use → he hides | CapabilityAccessManager consent store |

**How it's built (M5):** sound uses NAudio (MIT), the project's first outside package. A peak meter on the default speakers is read once a second; only while something is audible does he listen in (WASAPI loopback, analysed on the fly, never recorded) and he stops 10 s after it goes quiet, and whenever something is full screen. `BeatDetector` (pure, tested): bass energy (below ~150 Hz) jumping 1.45× over its last second is a kick; five or more kicks at an even pace (60–200 bpm, folded below 160) make `audio.beat` with the tempo; sound for 1.5 s is `audio.playing`, quiet for 3 s `audio.stopped`. He wears headphones and nods on the beat while music plays (listening), breaks into a dance on the beat now and then (at most 25 s, every 2 min), and covers up when the volume jumps above 80%. Volume and mute come from endpoint-volume callbacks. Mic and camera: the consent store is read once a second (only "in use" and the app's name). Clipboard: `GetClipboardSequenceNumber` 4×/s and which formats it holds (text, image, files); contents are never opened. Downloads and desktop: `FileSystemWatcher`, finished files only (no `.crdownload`/`.part`/temp), the kind from the extension; names are dropped at once. Recycle Bin: `SHQueryRecycleBin` every 2 s (filled, emptied). **Notifications, decided in M5:** `UserNotificationListener` does work without packaging, but its change event doesn't, and polling it costs ~20 ms of CPU each time (1% at every 2 s), so instead he watches the shell (ShellExperienceHost) un-hide its notification window, and checks 0.4 s later that it's small and didn't take the focus (the notification centre and quick settings live in the same app). No notification content is read.
| CPU / GPU / RAM | load, memory pressure | performance counters (incl. "GPU Engine") |
| GPU temperature | heat | WDDM adapter perf data (`D3DKMTQueryAdapterInfo`), as Task Manager does: no admin, any vendor |
| Network | disconnect / reconnect, big downloads | `NetworkChange`, interface byte counters |
| Devices | USB, headphones, controllers plugged in/out | `CM_Register_Notification` (no window), audio endpoint form factor |
| System | sleep, wake, lock, unlock, displays, dark/light mode, Do Not Disturb, updates | `SystemEvents`, registry watches |
| Time / you | time of day, weekend, idle time, long work streaks | clock, `GetLastInputInfo` |

**How it's built (M6):** every 2 s: CPU (`GetSystemTimes`), memory (`GlobalMemoryStatusEx`), GPU 3D load (one PDH wildcard query, ~0.5 ms) and GPU temperature (`D3DKMTQueryAdapterInfo` adapter perf data, read the way Task Manager does: no admin, no vendor SDK, so ADLX isn't needed). `LoadMeter` (pure, tested) adds hysteresis: CPU ≥ 85% for 10 s is high, ≤ 50% for 10 s normal again; memory 90/80%; GPU load 90/50%; GPU heat 80/70 °C. Network: address-change events, settled for 3 s, decide lost/back (an interface that's up, not loopback or a tunnel, with a gateway); bytes received are read every 8 s (≥ 4 MB/s for 15 s = big download). Devices: `CM_Register_Notification` for USB, HID and disk interfaces, gathered for 1.5 s (one device shows up as several) and reduced to the kind: controller (XInput `IG_`, Sony, Nintendo), drive, or USB; headphones and headsets from the sound devices' form factor. Mice and keyboards' HID parts are ignored. System: `SystemEvents` for sleep/wake, lock/unlock, display changes and dark/light mode; charger and battery from `GetSystemPowerStatus` (a desktop without a battery says nothing); a pending Windows Update restart from its registry key. **Do Not Disturb is skipped:** Windows has no documented way to read it. The clock (`Clockwork`, pure, tested), every 30 s: good morning (the first time you're around between 5 and 12), the weekend, up late (after midnight, at most hourly), and 90 minutes at the PC without a 5-minute break (a long gap between ticks, the PC asleep, counts as a break). Reactions: too hot (fanning and sweating, a new move), squeezed (memory), offline / online again, a coffee during big downloads, game on (controller), headphones on, bye (unplugged), charging, on battery, low and critical battery, fully charged, asleep while you're away (locked or asleep), welcome back, morning stretch, new screen, lights out / too bright (theme), update waiting, weekend!, yawn, take a break. Sound capture now polls with 80 ms buffers (measured: half the CPU of event-driven capture).

**How it's built (M4):** all sensors run on one thread of their own with its own message loop (`SensorHub`), so input hooks never wait on his drawing. The pure logic is separate and tested: `KeyboardMeter` (typing fast = 12 presses in 2 s, held keys count once; modifiers are read from the real key state at each press and a key counts as held only while its auto-repeat keeps coming, so a key-up lost to Win+L, Ctrl+Alt+Del or a full-screen game can't silence him; Enter; Backspace ×6 in 2.5 s; Caps Lock; Ctrl+C/X/V/S/Z, undo ×3 in 3 s; PrintScreen and Win+Shift+S; Alt+Tab, Win+Tab, Ctrl+Win+←/→), `MouseMeter` (flick ≥ 5000 px/s, wiggle = 6 quick left-right turns in 1.5 s, rage click = 4 clicks in 1.2 s in one spot, drag-select, 15 wheel notches in 2 s) and `WindowRules` (snap halves/quarters, fullscreen kind, Start menu, crash reporter). Window events use only foreground, move/size, minimize, show/hide/destroy WinEvents; **no location-change events** (they fire on every mouse move system-wide), so maximize, snap, Not Responding (`IsHungAppWindow`, 2 s) and the busy cursor come from a 4×/s check of the front window. Apps are known by their .exe name only, never window titles. Alt-Tab and Task View come from the keyboard, the Start menu from the front app; virtual desktop switches from Ctrl+Win+arrows and `IVirtualDesktopManager` on focus changes. Text and resize cursor shapes are left out (too chatty for no reaction). Settings → "Mouse and keyboard" (tray menu in M4) removes the input hooks altogether. Reactions stay mild with long cooldowns (risk 15): bye (app closed), whoa (maximize), neat (snap), impatient foot-tapping (Not Responding, busy cursor), whoosh (desktop switch), peek (Start, Alt-Tab, Task View), rage (rage clicks), scroll dizzy, type along (laptop while you type fast), sent! (Enter after fast typing), wince (Backspace or undo mashing), caps!, thumbs up (save), pose (screenshot).

**Games:** when a fullscreen game is detected, the mouse and keyboard hooks are fully removed (anti-cheat safety). Everything comes back when the game closes. **Decided in M4:** the hooks come out for anything full screen (game, video or presentation), checked once a second; that's simpler and just as safe.

**Can't see:** windows of apps run as administrator, and Windows security prompts.

## 8. Settings (tray menu + settings window)

Built in M8. Tray menu → **Settings…** (or double-click the tray icon). Every change applies at once and is saved to `%APPDATA%\MiniClawd\settings.json`; there's no OK button.

- **Him:** size (small, medium, large, huge), how solid he is (30–100 %), liveliness (chill, calm, normal, lively, chaotic), and the screen he lives on (all, or one; he drops onto it, and is kept on it).
- **Quiet hours** (off by default, 22:00–07:00, may run past midnight): he keeps to calm things he does on his own (sitting, sleeping, reading, coffee, music, laptop) and lets the PC's goings-on pass. You (grabbing, poking, coming back), Claude Code, the mic and camera, and anything urgent (priority 80 and up) still get a reaction. Also a tray toggle.
- **What he notices:** ten senses, each on or off: mouse and keyboard, windows and apps, sound and music, mic and camera in use, clipboard, downloads and Recycle Bin, load and heat, internet, devices, your PC's day. Each has a tooltip saying exactly what it reads. Off means not watched at all (hooks removed, sound capture stopped, polling skipped), not just ignored.
- **Claude Code:** connect or disconnect (the same dialog that shows the exact change to Claude Code's settings first), buddies for other sessions, clones for subagents, the model's hat: each on or off.
- **More:** his drawer on or off, start with Windows (a value in your own Run key, no admin), and a link to the debug window.

#### How it's built (M8)
- `PetSettings` (Brain project, pure, tested): the values, clamping, quiet hours past midnight, and reading old or broken files (missing values keep their defaults).
- Liveliness scales every cooldown (×3, ×1.7, ×1, ×0.6, ×0.35) and the rest before he picks something on his own (×4, ×2, ×1, ×0.6, ×0.35); quiet hours double that rest.
- `SensorHub.SetOff` gates each sensor's events, and stops what can be stopped.
- **Tuning pass:** short reactions to the PC can't repeat within 10 s (a test checks the whole catalogue). Longer cooldowns where they fired too often: curious 20 s, peek (Alt-Tab, Start) 30 s, whoosh 10 s, maximize and app closed 30 s, notifications 30 s, rage clicks 20 s, screenshot pose 30 s, internet lost and back 60 s, welcome back 30 s; and once per while for morning stretch (10 min), yawn (45 min), take a break (30 min), weekend (6 h).
- **Measured:** 422 ms CPU per 30 s while listening to music (0.06 % of a 24-thread CPU), 83 MB RAM.

## 9. Milestones

Each one ends with something you can run and play with.

| # | Milestone | Done when |
|---|---|---|
| 0 | **Setup** | Project folder chosen, .NET 10 SDK + GitHub CLI installed, GitHub repository with issues, board and automatic checks, empty app with tray icon runs. |
| 1 | **Body** | He idles, blinks, wanders the taskbar; drag feels like the in-app Clawd; throwing, landing on windows, riding moving windows. |
| 2 | **Brain** | Event bus, reaction catalogue, priority, cooldowns, mood, boredom, debug window. Brain tests pass. |
| 3 | **Claude** | Hooks installed (with your OK); every Claude step from section 6 shows; model looks; subagent clones; session buddies. |
| 4 | **Sensors 1** | Windows, apps, shell, fullscreen, mouse, cursor shape, keyboard actions. Hooks drop out during games. |
| 5 | **Sensors 2** | Audio beat dancing, mic/cam hiding, clipboard, files, Recycle Bin, notifications. |
| 6 | **Sensors 3** | CPU/GPU/RAM, network, devices, system events, time and idle. |
| 7 | **Drawer** | His drawer at the right screen edge: pull it out, put him away and take him out, he lives inside, decorate it with furniture, wallpapers and floors (§4). |
| 8 | **Settings + polish** | Settings window, start with Windows, quiet hours, sense toggles, tuning pass on every reaction, single .exe (§8). |

## 10. Testing

- **Automatic:** unit tests for the brain (priority, cooldowns, mood drift, combos), the sensors' pure rules, the Claude bridge and the body's maths.
- **Fake events:** a hidden "poke" menu in the debug window fires any event on demand, so every reaction can be checked without causing it for real.
- **Manual checklist per milestone:** e.g. maximize a window under him, unplug headphones, copy an image, run a Claude Code session with subagents.
- **Performance check:** Task Manager readings at idle, during music and during a game.

## 11. Risks

| Risk | Plan |
|---|---|
| Anti-cheat dislikes global input hooks | Remove the hooks completely while a fullscreen game runs. |
| Notification listener needs an app identity | It doesn't, but it can only be polled (too costly). Decided: detect the notification window appearing. |
| GPU temperature needs admin or vendor SDK | Solved in M6: WDDM adapter perf data gives it without admin or ADLX. |
| No public virtual-desktop event | Infer from window changes; accept the occasional miss. |
| Too many reactions = annoying | Cooldowns, activity-level slider, tuning pass in milestone 8. |
| Unsigned .exe → SmartScreen warning | Fine for personal use; click "Run anyway" once. |

## 12. GitHub workflow

Everything lives in the public GitHub repository `MiniClawd`.

- **Repository: public.** Includes this plan as `docs/PLAN.md`, a README with a GIF of him, a `.gitignore` for .NET, and the MIT license.
- **Fan project notice:** the README says plainly that Mini Clawd is an unofficial fan project, not made by or affiliated with Anthropic. All sprites are original pixel art.
- **Public-safe:** no personal paths, emails or machine details in code, commits or issues. Files are checked for keys and secrets before every push.
- **Issues:** one issue per milestone, with a checklist of its parts, plus separate issues for each risk from section 11. Labels: `body`, `brain`, `claude`, `sensors`, `drawer`, `settings`, `bug`, `idea`.
- **Project board:** columns To do → In progress → Done, so you can see where he's at.
- **Branches + pull requests:** each milestone is built on its own branch (`m1-body`, `m2-brain`, …) and lands through a pull request that closes its issue. The PR description says what changed and how to try it. Once you're happy with how the milestone feels, the GitHub side runs on its own: push, PR, CI fixes, merge when checks pass, release and board update.
- **Automatic checks (GitHub Actions):** every push builds the app and runs the tests on a Windows machine, so a broken build shows up right away.
- **Releases:** each finished milestone publishes a downloadable `MiniClawd.exe` on the repository's Releases page, tagged `v0.1`, `v0.2`, … Publishing a release triggers `release.yml`, which builds the self-contained single-file exe on a clean runner and attaches it, so no local paths end up in the binary.
- **Ideas later:** new reaction ideas go in as issues labelled `idea`.

Commits are written by Claude and marked as co-authored by Claude.

## 13. Before starting

1. Switch the model to **Opus High** for the build.
2. Pick a folder for the project (the chat's temporary folder is deleted with the session).
3. Install the .NET 10 SDK: `winget install Microsoft.DotNet.SDK.10`
4. Install the GitHub CLI: `winget install GitHub.cli`, then sign in yourself with `gh auth login`.
5. Git identity: commits in this repo use the GitHub login and its `users.noreply.github.com` address (set per-repo), so no personal email is published.
6. Decide: public or private repository.
7. Start milestone 0 + 1: create the repository, issues and board, then build his body.
