# Mini Clawd

A tiny pixel Clawd that lives on your Windows desktop. Drag him around, throw him, and watch him react (never with words, only animations, props and effects) to what happens on your PC and to every step Claude Code takes.

> **Unofficial fan project.** Mini Clawd is not made by, endorsed by, or affiliated with Anthropic. "Claude" and "Claude Code" are Anthropic's names. All sprites in this repository are original pixel art drawn for this project; none of Anthropic's artwork is used.

## Status

Early days. See [docs/PLAN.md](docs/PLAN.md) for the full plan and the [issues](../../issues) for progress per milestone.

| Milestone | What | Done |
|---|---|---|
| 0 | Setup: solution, CI, tray icon | ✅ |
| 1 | Body: sprites, idle animations, dragging, throwing, riding windows | ✅ |
| 2 | Brain: events, reactions, mood, debug window | |
| 3 | Claude Code reactions via hooks | |
| 4–6 | Sensors: windows, input, sound, devices, hardware, time | |
| 7 | AI eyes: a small local model that labels what's on screen | |
| 8 | Settings and polish | |

## Privacy

Everything runs on your PC. No keylogging (only counts and shortcuts), screen glances are off by default and never saved, there's an ignore list and a blindfold hotkey. The pet itself never contacts the internet.

## Run it

Download `MiniClawd.exe` from [Releases](../../releases) and run it. It's unsigned, so Windows SmartScreen may ask once: **More info → Run anyway**. He lives in the system tray; right-click the icon to quit.

Things to try:

- **Grab him** anywhere on his body and move him around: he follows the cursor, wiggles his legs and tilts as you swing him.
- **Throw him**: let go while moving. He flies, bounces off screen edges and lands with a squash.
- **Poke him**: a quick click makes him hop.
- **Windows are platforms**: he stands on the top edges of your windows, rides along when you move one, and falls when it closes or minimises.
- **Leave him alone**: he walks, sits, looks around and falls asleep after a couple of minutes.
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
