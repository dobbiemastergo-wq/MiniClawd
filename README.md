<div align="center">

<img src="site/img/icon-256.png" width="96" alt="Mini Clawd's pixel icon">

# Mini Clawd

**A tiny pixel crab that lives on your Windows desktop and reacts to everything you and Claude Code do.**

[![Latest release](https://img.shields.io/github/v/release/dobbiemastergo-wq/MiniClawd?label=download&color=d97757)](https://github.com/dobbiemastergo-wq/MiniClawd/releases/latest)
[![Build](https://github.com/dobbiemastergo-wq/MiniClawd/actions/workflows/build.yml/badge.svg)](https://github.com/dobbiemastergo-wq/MiniClawd/actions/workflows/build.yml)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-3b4a7a)
![.NET 10](https://img.shields.io/badge/.NET-10-512bd4)
[![MIT license](https://img.shields.io/badge/license-MIT-6fd08c)](LICENSE)

[**Website**](https://dobbiemastergo-wq.github.io/MiniClawd/) · [**Download**](https://github.com/dobbiemastergo-wq/MiniClawd/releases/latest/download/MiniClawd.exe) · [The plan](docs/PLAN.md) · [Ideas and bugs](https://github.com/dobbiemastergo-wq/MiniClawd/issues)

![Mini Clawd standing on the taskbar, being grabbed and tossed onto a window, dancing to music, then working with Claude Code in his hat and celebrating](docs/demo.gif)

<sub>Filmed from his real code on a made-up desktop (<a href="tools/FilmClawd.cs">tools/FilmClawd.cs</a>).</sub>

</div>

> **Unofficial fan project.** Mini Clawd is not made by, endorsed by, or affiliated with Anthropic. "Claude" and "Claude Code" are Anthropic's names. Every sprite here is original pixel art drawn for this project; none of Anthropic's artwork is used.

Mini Clawd is a desktop pet inspired by Clawd, the little crab in the Claude app. He walks along your taskbar and the tops of your windows. You can grab him, swing him around and throw him. He never talks: everything he feels shows in animations, props and little effects. Connect him to Claude Code and he acts out every step it takes. He also notices your music, your apps, your PC's load and the time of day. When you want him out of the way, put him in his own little drawer at the edge of the screen, which you can decorate.

He's light (well under 1% CPU) and private: everything stays on your PC.

## Contents

- [Features](#features)
- [Install](#install)
- [Connect him to Claude Code](#connect-him-to-claude-code)
- [Settings](#settings)
- [Privacy](#privacy)
- [Light on your PC](#light-on-your-pc)
- [FAQ](#faq)
- [Uninstall](#uninstall)
- [Build it yourself](#build-it-yourself)
- [How it's built](#how-its-built)
- [Credits](#credits)

## Features

### Pick him up

- **Grab him** anywhere on his body. The spot you grabbed stays under the cursor, his legs swing and he tilts as you move him.
- **Throw him**: let go while moving. He flies, bounces off the screen edges and lands with a squash.
- **Poke him**: a quick click makes him hop. Poke him a lot and he gets grumpy.
- **Windows are platforms**: he stands on the top edges of your windows, rides along when you move one, and falls when it closes or minimizes.

### A life of his own

Left alone, he finds things to do: wander, explore the edges of windows, juggle, play with a yo-yo, read a book, work on his tiny laptop, have a coffee, listen to music, play a handheld game, blow bubbles, stretch or take a nap. His mood (energy, happiness, nerves, grumpiness) drifts with the day and with what happens, and changes how he does things: a sleepy wave looks different from a grumpy one. When you've been away for two minutes he falls asleep, and he wakes up when you're back.

### Claude Code's sidekick

Once connected, he follows your Claude Code session, whether it runs in the desktop app's Code tab, a terminal or your IDE:

| Claude Code is… | He… |
|---|---|
| thinking | sits with a "…" thought bubble |
| reading files | puts on glasses and reads a book |
| editing | hammers away |
| running a command | types on his laptop |
| searching files | looks through a magnifier |
| on the web | scans with binoculars |
| waiting for you (a permission or a question) | waves for your attention |
| done | throws confetti |
| hitting an error | gets nervous |
| compacting the conversation | gets squished flat |

He wears a hat for the model: a wizard hat for Opus, a headband for Sonnet, a blossom for Haiku and a feather for Fable. Other running sessions walk along as little buddies with their own hats. Subagents follow him as see-through clones that vanish when they finish.

### Your PC's goings-on

| When you… | He… |
|---|---|
| open or close apps, maximize or snap windows | is curious, waves bye, goes "whoa", is pleased |
| wait on a frozen app or a spinning cursor | taps his foot |
| switch virtual desktops, scroll a lot, open Start or Alt-Tab | gets dizzy, peeks |
| type fast, hit Enter, mash Backspace, save, take a screenshot | types along, hops, winces, gives a thumbs up, poses |
| play music | puts on headphones, nods along and sometimes dances on the beat |
| turn on your mic or camera | hides until it's off |
| get a notification, finish a download, copy something | hops, is curious |
| fill or empty the Recycle Bin | munches, waves it bye |
| work the CPU or graphics card hard, or it gets hot | sweats and fans himself |
| lose the internet, or start a big download | gets nervous (and cheers when it's back), sips coffee |
| plug in a controller or headphones | grabs a game pad, puts on headphones |
| lock the PC or put it to sleep | sleeps, and waves when you're back |
| start the day, reach the weekend, stay up late, skip breaks | stretches good morning, celebrates, yawns, has a coffee to remind you to take a break |

He hides while a game or video runs full screen.

### His drawer

Touch the right edge of your screen, just above the taskbar, and a little wooden drawer peeks out. Pull it open to see his room. Drag him onto it to put him away and it slides shut; drag him out again (or double-click the handle) to take him out. Inside he keeps living: he reads by the bookshelf, listens to music on the beanbag and sleeps in his bed. When Claude Code needs you, the closed drawer rattles.

<div align="center">

![Mini Clawd in his drawer: reading by the bookshelf, listening to music on the beanbag, then sleeping in his bed](docs/drawer.gif)

</div>

Click the brush on the drawer front to decorate it. There are 14 pieces of furniture (bed, lamp, rug, plant, bookshelf, desk with a tiny laptop, beanbag, TV, aquarium, window, poster, picture, clock, string lights), 6 wallpapers and 5 floors, all original pixel art. Drag things in and move them around, right-click to flip them, and drag them out to remove them. At night the window shows a dark sky.

## Install

1. Download [**MiniClawd.exe**](https://github.com/dobbiemastergo-wq/MiniClawd/releases/latest/download/MiniClawd.exe) (Windows 10 or 11, 64-bit, about 50 MB; nothing else to install).
2. Run it. It isn't signed, so Windows SmartScreen may warn you once: click **More info → Run anyway**.
3. He drops onto your screen. He lives in the system tray: right-click the crab icon for the menu, or double-click it for Settings.

To have him start with Windows, turn on **Start Mini Clawd when I sign in to Windows** in Settings.

## Connect him to Claude Code

Right-click the tray icon → **Claude Code → Connect to Claude Code…** (or the **Connect…** button in Settings).

Mini Clawd shows you the **exact** change it will make to `~/.claude/settings.json` and asks first. It adds a few hooks that run Windows' own `curl` in the background to tell him what Claude Code is doing; Claude never waits for them. A backup of your settings is kept as `settings.json.before-miniclawd`, and **Disconnect** takes every hook out again. Sessions started after connecting show up; restart any that were already running.

The hooks only talk to him on `127.0.0.1` (your own PC). He reads only the kind of step, the tool name and the model, never your prompts, files or output.

## Settings

<div align="center">
<img src="site/img/settings.png" width="430" alt="The Mini Clawd settings window: size, solidness, liveliness and screen controls, quiet hours, ten switches for what he notices, Claude Code options, the drawer and start with Windows">
</div>

- **Him:** small, medium, large or huge; how solid he is (30–100%); liveliness from chill to chaotic; which screen he lives on.
- **Quiet hours** (for example 22:00 to 07:00): he keeps to calm things and lets the PC's goings-on pass. You, Claude Code and anything urgent still get a reaction. Also a quick toggle in the tray menu.
- **What he notices:** ten switches, one per sense. Each one's tooltip says exactly what it reads, and off means it isn't watched at all.
- **Claude Code:** connect or disconnect; show or hide buddies, clones and hats.
- **More:** his drawer on or off, start with Windows, and the debug window.

Settings are saved in `%APPDATA%\MiniClawd\settings.json`, and his drawer in `home.json` next to it.

## Privacy

Everything runs on your PC. Mini Clawd never contacts the internet and has no AI.

| He uses | He never reads or keeps |
|---|---|
| counts of key presses and a few shortcuts (Ctrl+S, Enter, Backspace…) | what you type |
| app names (the `.exe`), and whether a window opened, closed, moved or snapped | window titles or what's on your screen |
| how loud your PC's sound is, and its beat | the sound itself (nothing is recorded) |
| whether an app is using the mic or camera | what they hear or see |
| that you copied something, and whether it's text, an image or files | what you copied |
| the kind of a finished download (picture, music, archive…) | file names or contents |
| Claude Code's step kind, tool name and model | your prompts, files or Claude's answers |

The mouse and keyboard hooks are removed completely while anything is full screen (so anti-cheat software has nothing to complain about), and each sense can be switched off in Settings.

## Light on your PC

- About **0.06% of a 24-thread CPU** while he listens to music (measured). Less when he's calm, and nothing is drawn while he's in his drawer.
- About **80 MB** of memory.
- He draws only when something changes. Held or flying, he matches your screen's refresh rate (up to 144 fps); calm, he drops to 10 fps, and to 1 fps while hidden.
- During full-screen games and videos he hides, and his input hooks and sound capture stop.

## FAQ

**Is this made by Anthropic?** No. It's an unofficial fan project, inspired by the Clawd mascot. All art is original.

**Does it work without Claude Code?** Yes. Everything except the Claude Code reactions works on its own.

**Does it work with the Claude desktop app's chat?** Only Claude Code (in the desktop app's Code tab, a terminal or an IDE) has hooks. For the regular chat he only knows that Claude is the app in front.

**Why does Windows warn me about the download?** The .exe isn't code-signed. Each release is built from this repository's code by GitHub Actions ([release workflow](.github/workflows/release.yml)), on a clean machine.

**He got lost or stuck somewhere.** Tray menu → **Bring him back**.

**Can he live on my second screen?** Yes: Settings → **Lives on**.

**Where's the debug window?** Settings → **Open the debug window (his diary)**. It shows what he's doing and why, his mood (you can drag it), a live diary of events, and menus to fire any event or start any reaction.

**Mac or Linux?** Not yet: he's built on Windows features (layered windows, Windows hooks, WASAPI sound).

## Uninstall

1. In Settings, turn off **Start with Windows** and click **Disconnect…** for Claude Code.
2. Quit him from the tray menu and delete `MiniClawd.exe`.
3. Optionally delete `%APPDATA%\MiniClawd` (his settings and drawer).

## Build it yourself

Needs Windows 10/11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet build
dotnet test
dotnet run --project src/MiniClawd.App
```

Single-file release build, like the one on the Releases page:

```powershell
dotnet publish src/MiniClawd.App -c Release -r win-x64 -o publish
```

Handy while working on him:

- `MINICLAWD_DIARY_LOG=<file>` logs his brain's decisions and every Claude Code hook (kinds and ids only).
- `MINICLAWD_FPS_LOG=<file>` logs his real frame rate.
- `dotnet run tools/RenderArt.cs -- <folder>` writes PNG previews of the sprites and rebuilds the icon.
- `dotnet run tools/FilmClawd.cs` and `dotnet run tools/FilmDrawer.cs` film the GIFs on this page (needs ffmpeg).

## How it's built

```
Sensors (windows, input, sound, files, hardware, network, devices, time) ─┐
Claude bridge (Claude Code hooks → curl → 127.0.0.1) ─────────────────────┴→ Event bus → Brain → Body
```

| Folder | What's in it |
|---|---|
| `src/MiniClawd.App` | the tray app, settings window, debug window, Claude Code connect dialog |
| `src/MiniClawd.Body` | his window (a per-pixel-alpha layered window), sprites, physics, dragging, the drawer |
| `src/MiniClawd.Brain` | the event bus, the reaction catalogue, priorities, cooldowns, mood, settings |
| `src/MiniClawd.Sensors` | one class per sensor, on a thread of their own |
| `src/MiniClawd.Claude` | the local hook listener, sessions, and the settings.json editor |
| `art/` | every sprite as a text grid: one character per pixel, colours in `art/palette.txt` |
| `tests/` | 173 tests for the brain, the body's maths, the sensors' rules and the Claude bridge |
| `site/` | the [website](https://dobbiemastergo-wq.github.io/MiniClawd/) |

The full story, decisions included, is in [docs/PLAN.md](docs/PLAN.md). Every milestone shipped as a release:

| Release | Milestone |
|---|---|
| v0.1 | Setup: solution, CI, tray icon |
| v0.2 | Body: sprites, idle animations, dragging, throwing, riding windows |
| v0.3 | Brain: events, reactions, mood, debug window |
| v0.4 | Claude Code reactions, hats, buddies and clones |
| v0.5 | Sensors: windows, apps, mouse and keyboard |
| v0.6 | Sensors: sound, mic and camera, clipboard, files, notifications |
| v0.7 | Sensors: load and heat, network, devices, power, system, time |
| v0.8 | His drawer |
| v1.0 | Settings and polish |
| v1.0.1 | Security and fixes: only Claude Code's own hooks get in, no stuck keys after Win+L |

Ideas for new reactions are welcome as [issues](https://github.com/dobbiemastergo-wq/MiniClawd/issues) labelled `idea`.

## Credits

- Built with [Claude Code](https://claude.com/claude-code); commits are co-authored by Claude.
- Sound capture uses [NAudio](https://github.com/naudio/NAudio) (MIT); see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
- Inspired by Clawd from the Claude app. Mini Clawd's art is all original.

## License

[MIT](LICENSE)
