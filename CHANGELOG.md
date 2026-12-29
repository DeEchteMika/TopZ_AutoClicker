# Changelog

All notable changes to TopZ AutoClicker are recorded here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [2.1.2] - 2026-12-29

### Fixed
- The app didn't start when a profile was open the last time it was closed ("Exception has been thrown by the target of an invocation"). The last profile now opens again as intended.
- Error messages show the real cause instead of a general one. If the app can't start, it says so and closes, instead of staying behind without a window.

## [2.1.1] - 2026-12-04

### Fixed
- The window froze ("Not responding") at 100% during **Update now**. Windows scans a new program file when it is written and started, which can take seconds (longer in a OneDrive folder), and that happened on the thread that draws the window. Installing and starting the new version now run in the background; the bar shows *Checking and installing…* and *Starting…*. Measured: the longest pause went from 1.5 s to 5 ms.
- If the new version is installed but can't be started, the status bar says so instead of showing an error.

Note: the update *to* 2.1.1 still uses the old updater, so it can freeze one last time. Wait a few seconds; it finishes by itself.

## [2.1.0] - 2026-12-04

### Added
- **Resizable window:** drag the edges or corners, or maximize it. The cards get wider with the window and the step list in the Sequence tab grows with it. A tab that doesn't fit gets a scrollbar. Your size (and maximized) is remembered for next time.
  - Until you resize it, the window still fits each tab by itself.

### Changed
- **Hotkeys and safety** is back on the Simple tab, as in v1.2. The Settings tab now only holds Updates.

## [2.0.0] - 2026-12-04

Sequences and profiles.

### Added
- **Sequence tab:** build a list of steps that run in order, once, a set number of times, or until stopped.
  - Step types: **Click** (left/right/middle, single/double, at the cursor or at a spot you pick on screen), **Move mouse**, **Wait**, **Type text** (any characters, also é, € and emoji; a new line presses Enter; optional pause between keys), **Press key** (any key or combination, tap or hold for a time) and **Scroll** (up/down, number of notches).
  - Add a step after the selected one, edit it on the right, duplicate, move up/down and delete it. Keyboard: Del, Ctrl+↑/↓, Ctrl+D.
  - While running, the step being done is highlighted and the status bar shows the step and the number of loops.
- **Profiles:** save a sequence as a profile and open it again later, for example "bulk delete" or "form test".
  - Profiles are JSON files in `%AppData%\TopZ AutoClicker\Profiles`, picked from a list; *Open…* and *Save as…* also work with files anywhere.
  - New, Open…, Save (Ctrl+S), Save as…, Delete, and a button to show the profiles folder.
  - Unsaved changes are marked with `*`; the app asks before they would be lost (new, open, another profile, closing the app).
  - The last profile is opened again when the app starts.
  - A damaged or hand-edited profile gives a clear message instead of an error, and a profile from a newer version of the app says so.
- All safety stops work for sequences too: hotkeys, screen corners, maximum run time and the program-opening stop. A key a step holds is always released when the run stops.
- Checks before a sequence starts, naming the step that has a problem (position off-screen or in a corner, empty text, a key that is also a hotkey).

### Changed
- The window has three tabs: **Simple** (the clicker from v1), **Sequence** and **Settings** (hotkeys, safety and updates, which apply to both). Start runs the mode of the tab you used last.
- The Start button says what it starts: *Start clicking* or *Start sequence*.

## [1.2.0] - 2026-12-04

### Added
- Automatic updates. When the app starts it checks GitHub for a newer release. If there is one, a bar at the top says so, with **Update now**, **What's new** and a close button.
  - *Update now* downloads the new version, checks it against the release's SHA-256 checksum, replaces the program file in the same place and restarts. Your settings are kept. A download that doesn't match the checksum is never installed.
  - It never updates during a run, and never without your click.
  - New *Updates* section: turn the check at startup on or off, and *Check now*.
  - Only GitHub's public releases page is contacted; nothing about you or your PC is sent.
  - If the program file can't be replaced (for example in a protected folder), the release page opens so you can download it yourself.

## [1.1.1] - 2026-12-04

### Fixed
- Corner stop didn't fire in the corners where two screens meet (for example the top corners of the main screen when a second screen sits above it). Now **every corner of every screen** counts.
- A fast mouse movement that slid through a corner could be missed. Every physical mouse movement is now checked along its whole path, in both cursor-position modes.

## [1.1.0] - 2026-12-04

### Added
- Safety stop for runaway clicking: the run stops when programs are being opened, by default **2 programs within 10 seconds** (both adjustable, on by default). A program counts when it is started from the desktop, a folder, the taskbar or Start, or when it is a newly started program that opens a window. Background processes (Windows, updaters, browser helper processes) don't count. The status bar names the programs that were opened; they are not closed automatically.

## [1.0.0] - 2026-12-04

First release: everything OP AutoClicker does, plus a stop that always works.

### Added
- Click interval in hours, minutes, seconds and milliseconds (minimum 1 ms). Timing runs on its own high-priority thread on a fixed schedule, so it doesn't drift and doesn't burst to catch up after a delay.
- Mouse action: left, right or middle button; single or double click.
- Keyboard action: any key, optionally with Ctrl, Shift, Alt or Win.
  - *Press each interval*: tap the key every interval.
  - *Hold down*: keep the key pressed until the run stops, repeating it every interval like a held key.
- Repeat a set number of times, or until stopped.
- Position: current cursor, or fixed X/Y coordinates. *Pick…* hides the window and lets you click the spot on screen (right-click or Esc cancels; the click does not reach the program underneath).
- Configurable start/stop hotkey (default F6) and emergency stop hotkey (default Esc).
- Ways to stop a run that always work:
  - start/stop and emergency keys, even while the run holds Ctrl/Shift/Alt down; holding a hotkey down counts as one press, and the key never leaks to other programs or stays stuck;
  - moving the mouse into an outer screen corner (works with several monitors; can be turned off). In fixed-position mode, where the cursor jumps back every click, it follows your physical mouse movement instead;
  - optional maximum run time.
- Everything a run holds down is released when it stops, also when the window is closed during a run. If Windows blocks the release (an administrator program in front), the status bar says so.
- Per-monitor DPI awareness: coordinates are physical screen pixels, correct with display scaling and multiple monitors.
- Status bar with state, action count and run time.
- Settings are remembered between sessions in `%AppData%\TopZ AutoClicker\settings.json`; a damaged file falls back to safe values.
- Clear messages when settings can't work: a hotkey in use by another program, a fixed position off-screen or in a corner, a key that equals a hotkey, input blocked by a program running as administrator.
- App icon, self-contained single-file release build (`build-release.ps1`).
- Project setup: .NET 8 WPF solution, GPL-3.0 license.

[Unreleased]: https://github.com/DeEchteMika/TopZ_AutoClicker/compare/v2.1.2...HEAD
[2.1.2]: https://github.com/DeEchteMika/TopZ_AutoClicker/compare/v2.1.1...v2.1.2
[2.1.1]: https://github.com/DeEchteMika/TopZ_AutoClicker/compare/v2.1.0...v2.1.1
[2.1.0]: https://github.com/DeEchteMika/TopZ_AutoClicker/compare/v2.0.0...v2.1.0
[2.0.0]: https://github.com/DeEchteMika/TopZ_AutoClicker/compare/v1.2.0...v2.0.0
[1.2.0]: https://github.com/DeEchteMika/TopZ_AutoClicker/compare/v1.1.1...v1.2.0
[1.1.1]: https://github.com/DeEchteMika/TopZ_AutoClicker/compare/v1.1.0...v1.1.1
[1.1.0]: https://github.com/DeEchteMika/TopZ_AutoClicker/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/DeEchteMika/TopZ_AutoClicker/releases/tag/v1.0.0
