<img src="design/logo.png" width="140" alt="The Gloop logo: a G of blue liquid glass on white">

# Gloop

A glass dock, top bar, Start menu, search and a set of small tools for Windows 11. Free and open source.

**This is not made for everybody.** It is a personal project for me and my friends, who are into crypto, vibe coding and working with Claude. That is why it has coin prices, wallets and Claude limits next to the usual desktop things. You are welcome to use it too.

It runs next to the normal Windows desktop. It can hide the Windows taskbar while it runs, and the taskbar comes back when you quit.

<img src="docs/pictures/desktop-dark.png" width="830" alt="The desktop in dark mode: top bar, notes, quick panel and dock">

<img src="docs/pictures/desktop-light.png" width="830" alt="The same desktop in light mode">

**[Download GlassDesktop-Setup.exe](https://github.com/arybei/glass-desktop-app/releases/latest/download/GlassDesktop-Setup.exe)** for Windows 11, 64-bit

The pictures on this page are drawn by the app's own windows, with made-up songs, notes, prices and files in front of a drawn background.

## Contents

- [Install](#install)
- [Top bar](#top-bar): [quick panel](#quick-panel), [phone audio](#phone-audio), [iPhone app](#iphone-app), [iPhone screen and sound](#iphone-screen-and-sound), [login codes](#login-codes), [song and lyrics](#song-and-lyrics), [calendar](#calendar-and-notifications), [weather](#weather), [background apps](#background-apps), [messages](#messages-in-the-bar), [drop shelf](#drop-shelf)
- [Dock](#dock): [groups](#app-groups), [folders](#folders), [window previews](#window-previews)
- [Start menu](#start-menu) and [search](#search)
- [Windows](#windows): [Alt+Tab](#alttab), [overview](#window-overview), [zones](#zones), [arrange](#arrange-a-window), [stacks](#stacks), [links](#links), [Win+D](#wind), [workspaces](#workspaces), [hot corners](#hot-corners)
- [Tools](#tools): [quick look](#quick-look), [notes](#quick-notes), [clipboard](#clipboard-history), [screenshots and recording](#screenshots-and-screen-recording), [clips](#clips), [copy text](#copy-text-from-the-screen), [reminders](#reminders-and-timers), [today](#today), [screen time](#screen-time), [volume](#volume), [widgets](#desktop-widgets)
- [Coins](#coins): [chart and card](#chart-and-coin-card), [alerts](#coin-alerts), [recent coins](#recent-coins), [wallets](#wallets), [trading mode](#trading-mode)
- [Shortcuts](#shortcuts), [settings](#settings), [games](#games)
- [What goes online](#what-goes-online)
- [Build it yourself](#build-it-yourself)

## Install

1. [Download the installer](https://github.com/arybei/glass-desktop-app/releases/latest/download/GlassDesktop-Setup.exe) and open it. The app is not signed, so Windows may warn about an unknown publisher: choose "More info", then "Run anyway".
2. Choose Install. It is installed only for you and needs no administrator rights.
3. The settings open by themselves the first time. Later, open Gloop again from the Windows search to get to them.

**Coming from the zip?** Just run the installer. Your settings and notes come along if the old copy is running. You can delete the old folder afterwards.

**Updates:** the app looks for a new version once a day and asks before it installs one. You can also check under Settings, System, or turn this off there.

**Remove:** Windows Settings, Apps, Installed apps, Gloop.

**Memory:** about 520 MB on the PC it was measured on. Up to 300 MB of that is the list of file names for instant search, which you can turn off. Clips need more while they are on, about 400 MB for two minutes.

## Top bar

<img src="docs/pictures/top-bar.png" width="830" alt="The top bar with app name, coins, song, PC load, weather and clock">

A thin bar along the top of each screen. On the left are the app in front and its window title, and your coins if you use them. On the right are the current song, PC load (processor, memory, graphics card, temperature, network), the weather, search, background apps, sound and network, and the clock.

Drag the parts into the order you like under Settings, Top bar. Each one can be turned off. The bar can also hide itself until the pointer touches the top edge.

### Quick panel

<img src="docs/pictures/quick-panel.png" width="460" alt="The quick panel with volume sliders, switches and the current song">

Click the sound and network icons. The panel has:

- the main volume and the sound output
- a volume slider for each app that plays sound, and the volume inside Spotify
- the microphone, and the mute and deafen buttons of Discord
- Wi-Fi, Bluetooth, night light and do not disturb
- the brightness of each monitor that allows it
- screenshots and screen recording
- the battery level of Bluetooth devices that report it, with a warning at 15%
- the current song with its buttons

### AI limits and Claude

A ring shows how much of your Claude and Codex plans is left. Click it for each limit, when it starts over, and whether it lasts at the pace so far. For Claude, Gloop asks the Claude Code on your PC for `/usage` every five minutes, which uses none of your plan. That needs Claude Code 2.1.358 or newer, which the Claude desktop app brings along, and a sign-in in Claude Code: run `claude` once and type `/login`. For Codex, the numbers are the last ones it noted down on this PC, and the panel says how old they are.

Gloop can also say in the top bar when Claude Code is done or has a question while another window is in front. Both are off until you turn them on. Gloop reads files on this PC and never touches your sign-ins.

### Microphone and camera

An amber microphone or camera stands in the bar while an app uses one. Point at it to see which app.

### Phone audio

Makes the PC a Bluetooth speaker for your phone. Pair the phone in Windows first, then turn on "Phone audio" in the quick panel. If it says "Connect from phone", open the Bluetooth settings on the phone and tap the name of the PC.

New in version 1.1.0. So far it has been tried with an iPhone.

### iPhone app

<img src="docs/pictures/iphone.png" width="460" alt="The iPhone window with a drop area for files">

Sends photos, files, text and links between an iPhone and the PC over your home network, and controls the music and volume of the PC from the phone. Off until you search for "iPhone" and open it. Everything is encrypted with a key that is only in the pairing code.

The app is not in the App Store. [Download GlassDesktop.ipa](https://github.com/arybei/glass-desktop-app/releases/latest/download/GlassDesktop.ipa) and install it over USB with your own Apple ID, for example with [xtool](https://github.com/xtool-org/xtool). With a free Apple ID it has to be installed again every 7 days. Its code is in `ios`: `ios/build.sh` builds it on a Mac, and the GitHub workflow does the same without one.

### iPhone screen and sound

Shows the screen of the iPhone in a window on the PC, with the sound of its apps. In the iPhone app, tap "Show my screen", then "Start Broadcast". "Play my sound" sends only the sound, over Wi-Fi and without Bluetooth.

- The window can be moved, resized and turns with the phone. Closing it ends the sharing.
- A slider sets how loud the phone is on the PC.
- Discord, OBS and others can pick the iPhone window and hear its sound. The same sound over Bluetooth is muted meanwhile, so nothing plays twice.
- Everything on the phone is visible, notifications too. The microphone is never sent. Apps can hide protected films and music.
- The PC only shows the phone. iOS does not let other devices control it.

### Login codes

<img src="docs/pictures/login-codes.png" width="480" alt="The window that sets up login codes">

Finds login codes as they arrive and shows them in the top bar: click to copy, or let it copy them at once. They come from Windows notifications (also those of a phone in Phone Link), from SMS through a Shortcuts automation and the iPhone app, and from a Gmail or iCloud inbox with an app password. The inbox is only read. Messages are never stored or logged, and copied codes stay out of the clipboard history. Turn it off in Settings, Tools.

### Song and lyrics

<img src="docs/pictures/song-and-lyrics.png" width="460" alt="The song panel with cover, buttons and lyrics">

Click the song in the bar for its cover, position, buttons and lyrics. The line being sung is marked and moves along with the song. With Spotify there is also its volume and a heart that saves the song to Liked Songs. The panel can take on the colours of the cover, and it keeps a list of your last 50 songs.

The bar can show the line being sung in place of the title.

<img src="docs/pictures/floating-lyrics.png" width="760" alt="The line being sung in large text over the desktop">

Floating lyrics show the same line in large text over the desktop. Drag them anywhere; a right-click hides them.

### Calendar and notifications

<img src="docs/pictures/calendar-and-notifications.png" width="460" alt="The calendar with notifications above it">

Click the clock for a calendar and the notifications Windows still holds, with a switch for do not disturb.

### Weather

<img src="docs/pictures/weather.png" width="460" alt="The weather panel">

The temperature in the bar, and the next hours and days when you click it. Set the town under Settings, Top bar.

### Background apps

<img src="docs/pictures/background-apps.png" width="460" alt="The panel with the icons of background apps">

The small arrow shows the apps that run in the background, which Windows keeps in the corner of its taskbar. Click and right-click them as usual.

<img src="docs/pictures/app-menu.png" width="460" alt="The menu of a background app in glass">

Where an app uses an ordinary Windows menu, you see it in glass. Apps that draw their own menu keep it.

### Messages in the bar

<img src="docs/pictures/messages-in-the-bar.png" width="830" alt="The middle of the bar grown to show a new song">

A capsule of glass comes out of the middle of the bar for a new song, a recording or a finished download, and is drawn back up after a moment.

### Messages as a pill

Notifications can arrive as a pill of glass in the top right corner: who wrote, the app, and the text. A drop of glass comes out of the top bar and spreads into the pill, and is drawn back up when it leaves. The other windows swell and settle softly too. All of it stops when animations are off in the settings. Click it to open the app, or close it with the cross. It stays out of recordings, shared screens and games. A message that a second app or your phone sends too is shown once. Turn it on under Settings, Tools, and turn on Do not disturb under the clock, or Windows shows its own as well.

### Drop shelf

<img src="docs/pictures/shelf.png" width="460" alt="The shelf with three files">

Drag files to the top bar to park them, then drag them out again somewhere else, one by one or all together. The files stay where they are on the disk; the shelf only remembers them until the app quits.

## Dock

<img src="docs/pictures/dock.png" width="583" alt="The dock with app icons">

Your pinned and open apps, with the real app icons. A line below an icon marks an open app. Icons grow under the pointer, and you can change the size, the spacing, the corners and how much they grow.

- Drag icons to change their order. Right-click for pinning, windows and dock settings.
- Right-click an app and choose "Change icon" to give it a picture of your own, or the icon of another program.
- Turn the mouse wheel over an icon to change the volume of that app alone.
- Chat apps show their number of unread messages.
- A ring shows the progress while a browser downloads a file.
- The dock can hide while a window is in the way.

An icon hops until its app has opened. When an app wants your attention, the line below its icon turns amber.

### App groups

<img src="docs/pictures/dock-group.png" width="471" alt="An open group of four apps">

Drop one app on another to make a group. Click the group to open it and to change its name.

### Folders

<img src="docs/pictures/dock-folder.png" width="703" alt="A folder opened from the dock">

Put a folder in the dock to get to its files with one click.

### Window previews

<img src="docs/pictures/window-previews.png" width="520" alt="Live pictures of two windows above the dock">

Rest the pointer on an icon to see live pictures of its windows. Click one to go there, or close it right from the picture.

## Start menu

<img src="docs/pictures/start-menu.png" width="680" alt="The Start menu with pinned apps">

The Windows key opens a Start menu in the same glass, with your pinned apps, all apps, and buttons for settings, lock and power. Click your name for Documents, Downloads and Pictures. You can turn it off to keep the one from Windows. Combinations such as Win+E work as before. Over a full-screen window, the bar and the dock come along for as long as you use them.

## Search

<img src="docs/pictures/search.png" width="720" alt="Search results">

Alt+Space opens search from any app. It finds apps, files, folders, settings, workspaces and commands. The file finder keeps all file names in memory, so results appear while you type. Type a path such as `C:\Users` to look inside a folder.

<img src="docs/pictures/search-converter.png" width="720" alt="A conversion in the search">

It also calculates and converts units and money: `10 miles in km`, `$20 to eur`, `5 sol in usd`. Enter copies the result.

<img src="docs/pictures/search-emoji.png" width="720" alt="Emoji in the search">

Type `:` and a word to find an emoji. Enter copies it.

Installed Steam games are found too. "yt lo-fi" looks on YouTube; "gh", "g", "maps" and "wiki" do the same for GitHub, Google, Google Maps and Wikipedia.

## Windows

### Alt+Tab

<img src="docs/pictures/alt-tab.png" width="830" alt="Alt+Tab with live pictures">

Alt+Tab with live pictures of your windows, the last used first. You can close a window from here too.

### Window overview

<img src="docs/pictures/window-overview.png" width="830" alt="All open windows spread out">

Ctrl+Alt+Up spreads out all open windows. Click the one you want.

### Zones

<img src="docs/pictures/zones.png" width="830" alt="A window being dragged into one of three zones">

Hold Shift while you drag a window and let go over a zone: it fills that part of the screen. Each screen has its own zones, and you set their number and widths in the settings. Windows can return to their own zone and screen by themselves, and windows that are side by side can come to the front together.

### Arrange a window

<img src="docs/pictures/arrange-window.png" width="460" alt="The menu to arrange a window">

Right-click an app in the dock and choose "Arrange window" to put its window in a half or a quarter of the screen, or to fill it.

### Stacks

<img src="docs/pictures/window-stack.png" width="830" alt="Three windows in one place with tabs above them">

Several windows share one place, with tabs above them. Choose the windows under Settings, Zones. To take them apart, right-click the app in the dock and choose "Undo the stack".

### Links

<img src="docs/pictures/link-windows.png" width="460" alt="Choosing which windows belong together">

Link windows that belong together. When one of them comes to the front, the others come with it.

### Win+D

Win+D puts all windows away, and pressing it again brings every one of them back where it was, in the same order.

### Files

Win+E and every folder you open from the dock or the search open in the file explorer of Gloop. Under Settings, Tools it can show columns with a preview, or a sidebar with tabs, or be turned off; then folders open in the one of Windows, as do the Recycle Bin, phones, zip files and network places.

<img src="docs/pictures/files-columns.png" width="830" alt="The file explorer with columns and a preview">

It starts with a home page: your folders, the drives and the files you opened lately. The preview on the right works in every view and can be hidden with Alt+P.

<img src="docs/pictures/files-home.png" width="830" alt="The home page of the file explorer">

Four buttons at the top change between a list, pictures, columns and two folders side by side. Search looks through the whole PC or only this folder. Files can be dragged, copied, renamed and sent to the iPhone, and Ctrl+Z takes back the last step.

<img src="docs/pictures/files-sidebar.png" width="830" alt="The file explorer with a sidebar and tabs">

Useful keys: Space for quick look, F2 to rename, Ctrl+F to search, Ctrl+L to type a path, Ctrl+1 to Ctrl+4 for the views, Ctrl+T for a tab, Ctrl+H for hidden files.

### Workspaces

A workspace remembers which apps are open and where. Opening it starts what is missing and puts every window in its place. Save one under Settings, Workspaces, and open it from there or by its name in the search. See the [picture of the page](docs/SETTINGS.md#workspaces).

### Hot corners

Rest the pointer in a corner of the screen to open the overview, show the desktop or lock the PC. They are off until you choose something for a corner.

## Tools

### Quick look

<img src="docs/pictures/quick-look.png" width="830" alt="A picture opened with quick look">

Press Space on a file in File Explorer or on the desktop to see what is in it, without opening an app. The arrow keys go to the next file, and Space or Escape closes it.

### Quick notes

<img src="docs/pictures/quick-notes.png" width="720" alt="The notes window">

Ctrl+Alt+N opens your notes. They are saved as you type, on this PC only.

### Clipboard history

<img src="docs/pictures/clipboard-history.png" width="640" alt="The list of copied texts and pictures">

Ctrl+Alt+V shows what you copied. Enter pastes, Delete removes and Ctrl+P pins. The list is only in memory and is forgotten when the app quits. Copies that password managers mark as private are left out.

### Screenshots and screen recording

<img src="docs/pictures/screenshot-and-recording.png" width="826" alt="The panel for screenshots and recordings">

Take a picture of an area, a window or the whole screen: it is copied and saved. Or record one of them as an MP4 video, with or without sound.

### Clips

Keeps the last seconds of a whole screen, with the sound of the PC. Press Alt+F8 to save them as a video in `Videos\Gloop clips`. It never switches to a single game or window, and the shortcut is meant to work in games too.

Off until you turn it on under Settings, Tools. There you also set the length (15 seconds to 2 minutes), the screen, 30 or 60 pictures per second, and whether your microphone is heard. While it is on, the screen is recorded all the time, but only into memory: nothing is written to the disk until you press the shortcut.

### Copy text from the screen

Press Ctrl+Alt+O and select an area: the text in it is copied, also from pictures and videos. Windows reads it on your PC. If a coin address was misread, the likely readings are checked at Jupiter and the one that exists is copied.

### Reminders and timers

<img src="docs/pictures/reminder.png" width="460" alt="A reminder below the top bar">

Type "pizza in 12 min", "timer 5 min" or "call mum at 6" in the search and press Enter. The reminder stays on the screen until you answer it.

### Today

<img src="docs/pictures/today.png" width="460" alt="The day at a glance">

Weather, reminders, coins and your latest note. It comes once a day when you first sit down, and any time from the search.

### Screen time

<img src="docs/pictures/screen-time.png" width="460" alt="Time per app over seven days">

How long you used each app, today and in the last 7 days. Off until you turn it on under Settings, Tools. Only the names of apps are kept, on this PC, for five weeks.

### Volume

<img src="docs/pictures/volume.png" width="460" alt="The volume under the top bar">

The volume keys show a small glass display in place of the one from Windows.

### Desktop widgets

<img src="docs/pictures/desktop-widgets.png" width="830" alt="Widgets on the desktop">

Clock, weather, calendar, song, coins, PC load and your latest note, on the desktop behind all windows. Drag them where you like.

## Coins

Prices only, no trading: the app never asks for a private key and cannot send anything from a wallet.

Add up to 6 coins to the top bar under Settings, Coins. Large coins show their price and smaller ones their market cap.

### Chart and coin card

<img src="docs/pictures/coin-chart-and-card.png" width="784" alt="The chart on hover and the card of a copied coin">

Rest the pointer on a coin for its chart. You choose the length of each candle in the chart itself, from one second to one day.

Copy the address of a coin anywhere and a card comes up with its market cap, chart, liquidity, volume, age and holders. From there you can add it to the bar or open its page.

### Coin alerts

<img src="docs/pictures/coin-alert.png" width="460" alt="Setting an alert for a coin">

Right-click a coin and choose "Set an alert". Type a value such as 5M and you are told once when the coin passes it.

### Recent coins

<img src="docs/pictures/recent-coins.png" width="500" alt="The list of coins that were copied">

The last 50 coins you copied, what they were worth then and what they are worth now.

### Wallets

<img src="docs/pictures/wallets.png" width="460" alt="Two wallets with their tokens">

Shows the SOL and tokens in Solana wallets by their public address. It only reads.

### Trading mode

Ctrl+Alt+T puts J7, Axiom and Discord in their places and silences all other apps. Press it again to bring the sound back.

## Shortcuts

<img src="docs/pictures/shortcuts.png" width="830" alt="The list of shortcuts">

Ctrl+Alt+H shows all shortcuts. Every one of these can be changed in the settings.

| Keys | What they do |
| --- | --- |
| Windows key | Start menu |
| Alt+Space | Search |
| Alt+Tab | Switch windows |
| Win+D | All windows away, and back |
| Win+E | Files |
| Space on a file | Quick look |
| Ctrl+Alt+V | Clipboard history |
| Ctrl+Alt+N | Quick notes |
| Ctrl+Alt+Up | Window overview |
| Ctrl+Alt+T | Trading mode |
| Ctrl+Alt+O | Copy text from the screen |
| Ctrl+Alt+H | List of shortcuts |

The Windows key, Alt+Tab, Win+D, Win+E and Space keep their keys, but each can be turned off. Stacks, floating lyrics, recent coins and Today have no shortcut until you set one.

## Settings

<img src="docs/pictures/settings-look.png" width="830" alt="The Look page of the settings">

Light or dark, how clear and colourful the glass is, any accent colour or the one from your wallpaper, shadows, text size and animation speed. Almost every feature above has its own switch.

<img src="docs/pictures/settings-search.png" width="830" alt="Finding a setting by name">

The search in the settings finds any of them by name.

**[See every settings page](docs/SETTINGS.md)**

## Games

Add your games under Settings, Game mode. While one of them is in front, the bar, the dock, the shortcuts and the listening for keys are off.

Quit Gloop before you play something with a strict anti-cheat, such as VALORANT.

## What goes online

Login codes from email are read straight from your mail provider, only if you set it up. The iPhone app talks to your PC directly, not through any service. No account, no ads, no tracking. The app asks these services, and only for the features you use:

| Service | For | What is sent |
| --- | --- | --- |
| GitHub | Updates, once a day | Nothing about you |
| Open-Meteo | Weather | The town you set |
| LRCLIB | Lyrics | Title, artist and length of the song |
| CoinGecko, Binance, Coinbase | Prices and charts of large coins, money conversion | Which coins or currencies |
| Jupiter, DexScreener, GeckoTerminal | Other coins and their charts, coins whose address you copy | The name or address of the coin |
| Discord, through its app on your PC | "Playing Gloop" in your status, off until you turn it on | That Gloop runs and since when, with a button to this page |
| YouTube, GitHub, Google, Wikipedia, in your browser | Quick words such as "yt lo-fi" in the search | What you typed after the word, once you press Enter |
| Anthropic, through Claude Code on your PC | AI limits, off until you turn them on | The question how much of your plan is left |
| Solana's public server | Wallets | The public address of the wallet |

As with any website, each service sees your internet address. Settings, notes, reminders, screen time, song history and copied coins are saved next to the program on your PC. The log it keeps there has no window titles, song names or typed text.

## Build it yourself

You need:

- Windows 11
- the C# compiler from Visual Studio or its Build Tools
- the Windows 11 SDK, version 10.0.26100
- [Rust](https://rustup.rs), only for the instant file search

```powershell
.\build.ps1 -Out GlassDesktop
```

```powershell
.\files\build.ps1
```

The first builds `bin\GlassDesktop.exe`, the second puts the file finder `GlassFiles.exe` next to it. Without the second one, search uses the Windows index.

[docs/CODE.md](docs/CODE.md) explains how the code is laid out, how to test it, how these pictures are drawn and how a release is made.

Found a bug or have an idea? [Open an issue](https://github.com/arybei/glass-desktop-app/issues).

## Licence

[MIT](LICENSE): use it, change it and share it, as long as the licence stays with it. The liquid glass is based on code by Sougata, see [THIRD-PARTY.md](THIRD-PARTY.md).

Not connected with Microsoft, Spotify, Discord or any other company named here. App icons belong to their owners.
