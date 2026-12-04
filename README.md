# TopZ AutoClicker

A Windows autoclicker that is as easy to use as OP AutoClicker, with a stop that always works,
and sequences of steps you can save as profiles. Recording and smart waiting follow.

![TopZ AutoClicker: a sequence of steps](docs/screenshot-sequence.png)

## Download

Get `TopZ_AutoClicker-vX.Y.Z-win-x64.exe` from the [latest release](https://github.com/DeEchteMika/TopZ_AutoClicker/releases/latest).
It is one self-contained file: no installer and no .NET needed. Windows 10 or 11, 64-bit.

Already have it? From v1.2.0 on, the app tells you when a new version is out and installs it with one click.
Older versions (v1.0.0 – v1.1.1) need to be replaced by hand once.

### Windows blocks the app?

TopZ AutoClicker is not code-signed yet, and every new version is a file Windows hasn't seen before. Depending on your settings, Windows may stop it the first time:

**"Windows protected your PC" (SmartScreen)**
Click **More info → Run anyway**. You only need to do this once per version.

**"Smart App Control blocked a file that may be unsafe"**
Smart App Control blocks unknown, unsigned programs and has no "Run anyway" button. What you can do:
- **Wait, delete the file and download it again.** Smart App Control checks programs with Microsoft's cloud. A new version is often allowed after a while, once Microsoft has seen and scanned it. Delete the blocked file, download it again from the release page and start the new download.
- **Or turn Smart App Control off:** Windows Security → App & browser control → Smart App Control settings → Off. Microsoft Defender's antivirus keeps protecting your PC. On up-to-date Windows 11 (24H2/25H2) you can turn it back on later; on older versions that needs a reset of Windows.

**Is it safe?** The full source code is on this page, and every release lists a SHA-256 checksum. Compare it with your download (`Get-FileHash` in PowerShell) to check the file wasn't changed. Code signing is planned, so Windows will trust new versions sooner.

## Features

### Simple clicker

![Simple clicker](docs/screenshot-simple.png)

- **Interval** in hours, minutes, seconds and milliseconds (down to 1 ms, with precise timing that doesn't drift)
- **Mouse click:** left, right or middle button; single or double click
- **Key press:** any key, with Ctrl/Shift/Alt/Win; press it every interval, or **hold it down** until the run stops
- **Repeat** a set number of times, or until stopped
- **Position:** the current cursor, or a fixed spot that you **pick by clicking on screen**

### Sequences and profiles (v2)

- Build a **sequence of steps**: click (at the cursor or a picked spot), move the mouse, wait, type text (any characters), press or hold a key, scroll
- Edit, duplicate, reorder and delete steps; run the sequence once, N times or until stopped
- While it runs, the current step is highlighted
- **Save sequences as profiles** (JSON files), for example "bulk delete" or "form test", and open them again; the last one reopens at startup

### Safety and settings

- **Hotkeys you can change:** start/stop (default **F6**) and emergency stop (default **Esc**)
- **Stops that always work:**
  - the start/stop key and the emergency key, even while the run holds a key or modifier down
  - moving the mouse into a **corner of any screen** (also where two screens meet)
  - an optional **maximum run time**
  - a **runaway stop**: when the clicking starts opening programs (by default 2 within 10 seconds), the run stops and tells you which ones
  - when a run stops, every key and button it held is released
- **DPI-aware and multi-monitor:** coordinates are real screen pixels, so they stay right with display scaling and a second screen
- **Resizable window** that remembers its size
- Remembers your settings (`%AppData%\TopZ AutoClicker\settings.json`)
- **Updates itself:** when a new version is out, a bar at the top offers **Update now**; one click downloads it, checks it and restarts (from v1.2.0; turn the check off under *Updates*)

## Good to know

- Windows does not let a normal program send input to a program that runs **as administrator**. To automate such a program, run TopZ AutoClicker as administrator too.
- While running, the settings are locked. Clicks or keys that land on TopZ AutoClicker itself can't change them.
- A fixed position in a screen corner is refused while the corner stop is on, because it would stop the run straight away.

## Roadmap

| Version | What |
|---|---|
| **v1** | OP AutoClicker level, configurable hotkeys, emergency stop; v1.1 adds the runaway stop, v1.2 automatic updates |
| **v2** | Sequences of steps (click, move, wait, type, press key, scroll), profiles saved as JSON |
| v3 | Record mouse and keyboard into an editable sequence |
| v4 | Wait for a pixel color or image, random variation, small always-on-top overlay |

Not in scope: anything aimed at bypassing a game's anti-cheat or an online service's rules. This is a tool for desktop automation and testing on your own machine.

## Build from source

Needs the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
dotnet build                 # debug build
.\build-release.ps1          # self-contained exe in artifacts\
```

Or open `TopZ_AutoClicker.sln` in Visual Studio 2022.

## Changes

See [CHANGELOG.md](CHANGELOG.md).

## License

GPL-3.0. See [LICENSE](LICENSE).
