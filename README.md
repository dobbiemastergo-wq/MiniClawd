# Mini Clawd

A tiny pixel Clawd that lives on your Windows desktop. Drag him around, throw him, and watch him react (never with words, only animations, props and effects) to what happens on your PC and to every step Claude Code takes.

![Mini Clawd standing on the taskbar, being grabbed and tossed onto a window, dancing to music, then working with Claude Code in his hat and celebrating](docs/demo.gif)

<sub>Filmed from his real code on a made-up desktop ([tools/FilmClawd.cs](tools/FilmClawd.cs)).</sub>

> **Unofficial fan project.** Mini Clawd is not made by, endorsed by, or affiliated with Anthropic. "Claude" and "Claude Code" are Anthropic's names. All sprites in this repository are original pixel art drawn for this project; none of Anthropic's artwork is used.

## Status

Complete: every milestone is done. See [docs/PLAN.md](docs/PLAN.md) for the full plan and the [issues](../../issues) for progress per milestone.

| Milestone | What | Done |
|---|---|---|
| 0 | Setup: solution, CI, tray icon | ✅ |
| 1 | Body: sprites, idle animations, dragging, throwing, riding windows | ✅ |
| 2 | Brain: events, reactions, mood, debug window | ✅ |
| 3 | Claude Code reactions via hooks | ✅ |
| 4 | Sensors: windows, apps, mouse and keyboard | ✅ |
| 5 | Sensors: sound, mic and camera, clipboard, files, notifications | ✅ |
| 6 | Sensors: load and heat, network, devices, power, system, time | ✅ |
| 7 | Drawer: his own little drawer at the screen edge to put him away in, which you decorate | ✅ |
| 8 | Settings and polish | ✅ |

## Privacy

Everything runs on your PC. No keylogging (only counts and shortcuts), no reading what's on your screen or in your windows (apps are known by their .exe name only), no AI. The pet itself never contacts the internet.

## Run it

Download `MiniClawd.exe` from [Releases](../../releases) and run it. It's unsigned, so Windows SmartScreen may ask once: **More info → Run anyway**. He lives in the system tray; right-click the icon to quit.

Things to try:

- **Grab him** anywhere on his body and move him around: he follows the cursor, his legs swing freely and he tilts as you swing him.
- **Throw him**: let go while moving. He flies, bounces off screen edges and lands with a squash.
- **Poke him**: a quick click makes him hop. Poke him a lot and he gets grumpy.
- **Windows are platforms**: he stands on the top edges of your windows, rides along when you move one, and falls when it closes or minimises.
- **Leave him alone**: he finds things to do: wander, explore window edges, juggle, play with a yo-yo, read, work on his laptop, have a coffee, listen to music, play a handheld game, blow bubbles, stretch, nap. When you're away for two minutes he falls asleep.
- **Connect him to Claude Code**: tray icon → **Claude Code → Connect to Claude Code…** shows the exact change to `~/.claude/settings.json` and asks first (a backup is kept; **Disconnect** takes it out again). Then he follows your Claude Code session (desktop Code tab, terminal or IDE): "..." while it thinks, glasses and a book while it reads files, a hammer while it edits, his laptop for commands, a magnifier for searches, binoculars for the web, waving when it needs your permission, confetti when it's done, squished flat while it compacts. He wears a hat for the model (wizard hat Opus, headband Sonnet, blossom Haiku, feather Fable). Other running sessions show up as small buddies beside him, and subagents as see-through clones that vanish when they finish. The hooks only talk to him on `127.0.0.1`, run in the background so Claude never waits, and he reads only the step type, tool name and model, never your prompts or files.
- **Use your PC**: he notices what you do. Open an app and he's curious, close one and he waves bye, maximize a window and he goes "whoa", snap one to a side and he's pleased. He taps his foot when an app is Not Responding or the cursor spins, gets dizzy when you switch virtual desktops or scroll a lot, and peeks when you open Start or Alt-Tab. Type fast and he types along on his laptop, then hops when you hit Enter; mash Backspace and he winces; save and he's happy; take a screenshot and he poses. Mouse and keyboard are counts and shortcuts only, never what you type; Settings → **Mouse and keyboard** switches that off, and it's always off while something is full screen (games).
- **Play music**: he puts on headphones and nods along, and now and then dances on the beat. Mute it and he stops; crank the volume and he covers up. Turn on your mic or camera and he hides until it's off. He hops when a notification pops up or a download finishes, is curious when you copy something, munches when you put something in the Recycle Bin and waves it bye when you empty it. Sound is analysed live and never recorded; only file kinds and app names are used, never names, contents or what's copied.
- **Your PC's day**: he sweats and fans himself when the CPU or graphics card works hard or gets hot, gets nervous when the internet drops and cheers when it's back, sips coffee during big downloads, picks up a game pad when you plug in a controller, puts on headphones when you do, naps while the PC is locked or asleep and waves when you're back. He stretches good morning, celebrates the weekend, yawns late at night, and after 90 minutes without a break he has a coffee to remind you.
- **His drawer**: touch the right edge of your screen just above the taskbar and a little drawer peeks out. Pull it open to see his room, drag him in to put him away (he keeps living in there: sleeping in bed, reading, playing), and drag him out again. Click the brush to decorate: beds, a bookshelf, a desk with a tiny laptop, a TV, an aquarium, posters, string lights, wallpapers and floors. Right-click furniture to flip it; drag it out of the room to remove it.
- **Settings**: right-click the tray icon → Settings… (or double-click it). Make him bigger or smaller, a bit see-through, more chill or more lively, keep him on one screen, set quiet hours, switch off anything you don't want him to notice, and start him with Windows.
- **Peek inside his head**: Settings → **Open the debug window** shows what he's doing and why, his mood (drag the sliders to change it), a live diary of events and decisions, a poke menu to fire any event (try `claude.done`, `audio.beat`, `claude.error`) and a Do menu to start any reaction.
- **Right-click him** (or the tray icon) for size, "Bring him back" and Quit. He hides while a full-screen game or video is running.

## Build it

Needs Windows 10/11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet build
dotnet test
dotnet run --project src/MiniClawd.App
```

Single-file release build:

```powershell
dotnet publish src/MiniClawd.App -c Release -r win-x64 -o publish
```

Sprites are plain text grids in [`art/`](art) (one character per pixel, colours in `art/palette.txt`). After editing them, `dotnet run tools/RenderArt.cs -- <folder>` writes PNG previews and rebuilds the icon.

## License

[MIT](LICENSE)
