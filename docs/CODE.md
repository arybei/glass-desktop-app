# How the code works

C# on .NET Framework 4.8 with WPF, written in code only: no XAML files and no packages. The file finder is a small Rust program.

[Back to the guide](../README.md)

## Folders

| Folder | What is in it |
| --- | --- |
| `src/Program.cs` | Starts everything and connects the parts |
| `src/Core` | Glass windows, theme, settings, list of apps, open windows, Windows key, updates, removal |
| `src/TopBar` | The bar at the top of each screen |
| `src/BarExtras` | What is in the bar: song, lyrics, PC load, weather, calendar, coins, wallets |
| `src/QuickPanel` | Volume, microphone, Wi-Fi, Bluetooth, phone audio, media buttons, Spotify and Discord controls |
| `src/Tray` | The panel of background apps |
| `src/Dock` | The dock, its groups and menus |
| `src/Start` | The Start menu |
| `src/Search` | Search, calculator, converter, emoji, folders by path |
| `src/Switcher`, `src/Overview` | Alt+Tab, window overview, window previews, arranging windows |
| `src/Zones`, `src/Workspaces` | Zones, stacks, links, saved workspaces |
| `src/Tools`, `src/Recording` | Clipboard history, screenshots, volume display, folder popup, screen recording |
| `src/Files` | The file explorer. It runs as a process of its own (`GlassDesktop.exe --files`), only reads the settings, and asks the main program for files by name and the phone through a pipe |
| `src/Codes` | Login codes from notifications, SMS and mail |
| `src/PhoneLink`, `ios` | The PC side of the iPhone app, and the app itself |
| `src/Daily` | Reminders, coin alerts, text from the screen, screen time, the Today panel |
| `src/QuickLook`, `src/Notes`, `src/Notifications`, `src/Widgets` | One feature each |
| `src/Extras` | Floating lyrics, drop shelf, middle of the bar, coin charts, downloads, trading mode |
| `src/SettingsUi` | The settings window |
| `files` | The file finder, in Rust |
| `setup` | The installer, also used for updates |
| `tests` | Checks, measurements and the pictures of the guide |

## The glass

`GlassWindow` in `src/Core/Glass.cs` is the base of every glass window. Windows blurs what is behind it, and `GlassEffect.cs` puts a colour filter over that blur so text stays readable on any wallpaper. The shadow is drawn in a window of its own. Without blur, for example when transparency is off in Windows, the windows get a solid colour.

Positions and sizes of windows are in physical pixels, the layout inside them is in WPF units. The scale can differ between screens.

## Rules

- Nothing permanent changes in Windows. What the app hides comes back when it quits.
- Slow work (disk, network, devices) stays off the UI thread, and the app survives when a device or a service is missing.
- A feature that is off does no work. There are no fast timers while nothing moves.
- The log never contains window titles, file names, song names or typed text.
- One accent colour, plain short texts, real app icons. Motion takes 120 to 220 ms and can be turned off.
- Every control has a name for screen readers.

## Build

```powershell
.\build.ps1 -Out GlassDesktop
```

```powershell
.\files\build.ps1
```

Both put their program into `bin`. The app saves its settings next to itself, so a build in `bin` has settings of its own.

## Tests

The scripts in `tests` ending in `.sh` run in Git Bash. A test is a small program built from the parts it needs:

```sh
tests/check.sh ZonesTest
```

Some tests open windows for a moment, so leave the mouse alone while they run. `install.sh`, `quit.sh`, `final.sh` and `bench.sh` work with an installed copy; set `GLASS_DESKTOP` to its folder first.

`bench.sh` compares the PC with and without the app: frame rate, late frames, processor and memory.

## Pictures

```sh
tests/pictures.sh
```

Draws all pictures in `docs/pictures`; add names such as `dock` to draw only those. The windows are the real ones, filled with made-up data, but nothing appears on your screen and nothing is taken from it. The background is drawn too, and the blur behind the glass is calculated.

## Release

1. Raise the version in `src/Core/Version.cs`.
2. `.\release.ps1` builds `bin\release\GlassDesktop-Setup.exe`. `tests/setup.sh` checks installing, updating and removing.
3. Publish it as a release; the command is at the top of `release.ps1`. Every copy that looks for updates finds it within a day.
