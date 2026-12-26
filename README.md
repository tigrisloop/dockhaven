<div align="center">

<h1>
  <img src="docs/images/harbor-d.png" alt="Dockhaven" width="800" />
</h1>

**Dockhaven brings a frosted-glass dock, widgets and a Start launcher to Windows 10 and 11.**

Free · open source · no account · no telemetry

[![Build](https://github.com/tigrisloop/dockhaven/actions/workflows/build.yml/badge.svg)](https://github.com/tigrisloop/dockhaven/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/tigrisloop/dockhaven?sort=semver)](https://github.com/tigrisloop/dockhaven/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20x64-0078D4)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)
[![Stars](https://img.shields.io/github/stars/tigrisloop/dockhaven?style=flat)](https://github.com/tigrisloop/dockhaven/stargazers)
[![Issues](https://img.shields.io/github/issues/tigrisloop/dockhaven)](https://github.com/tigrisloop/dockhaven/issues)
[![PRs welcome](https://img.shields.io/badge/PRs-welcome-brightgreen.svg)](CONTRIBUTING.md)

Dockhaven 1.2.0 · **[Windows downloads](https://github.com/tigrisloop/dockhaven/releases/latest)**

**[Watch the overview (1:04)](docs/media/dockhaven-overview.mp4?raw=true)** · [Features](#features) · [Install](#install) · [Build](#build-from-source) · [Security](SECURITY.md) · [Contributing](CONTRIBUTING.md)

<a href="docs/media/dockhaven-overview.mp4?raw=true">
  <img src="docs/media/overview.webp" alt="Watch the Dockhaven overview featuring the magnifying dock, Alt+Tab layouts, widgets and themes" width="800" />
</a>

Overview · MP4 · 8 MB · [Watch the full tour (3:04)](docs/media/dockhaven-tour.mp4?raw=true) · [Watch the 27-second launch film](docs/media/dockhaven-launch.mp4)

<sub>Previews combine Dockhaven captures with animated examples and sample data.</sub>

</div>

**Read this page in your language** (short, machine-translated versions; corrections are welcome): [Türkçe](docs/readme/README.tr.md) · [العربية](docs/readme/README.ar.md) · [Español](docs/readme/README.es.md) · [Français](docs/readme/README.fr.md) · [Deutsch](docs/readme/README.de.md) · [Русский](docs/readme/README.ru.md) · [فارسی](docs/readme/README.fa.md) · [اردو](docs/readme/README.ur.md) · [हिन्दी](docs/readme/README.hi.md) · [Bahasa Indonesia](docs/readme/README.id.md) · [中文](docs/readme/README.zh.md) · [Português](docs/readme/README.pt.md) · [日本語](docs/readme/README.ja.md) · [한국어](docs/readme/README.ko.md) · [繁體中文](docs/readme/README.zh-TW.md) · [Italiano](docs/readme/README.it.md) · [Nederlands](docs/readme/README.nl.md) · [Polski](docs/readme/README.pl.md) · [Українська](docs/readme/README.uk.md) · [Tiếng Việt](docs/readme/README.vi.md) · [ไทย](docs/readme/README.th.md) · [עברית](docs/readme/README.he.md) · [Bahasa Melayu](docs/readme/README.ms.md) · [বাংলা](docs/readme/README.bn.md) · [தமிழ்](docs/readme/README.ta.md) · [Svenska](docs/readme/README.sv.md) · [Dansk](docs/readme/README.da.md) · [Norsk bokmål](docs/readme/README.nb.md) · [Suomi](docs/readme/README.fi.md) · [Čeština](docs/readme/README.cs.md) · [Slovenčina](docs/readme/README.sk.md) · [Română](docs/readme/README.ro.md) · [Magyar](docs/readme/README.hu.md) · [Ελληνικά](docs/readme/README.el.md) · [Български](docs/readme/README.bg.md) · [Hrvatski](docs/readme/README.hr.md) · [Srpski](docs/readme/README.sr-Latn.md) · [Slovenščina](docs/readme/README.sl.md) · [Lietuvių](docs/readme/README.lt.md)

## Why Dockhaven

Pin your favorite apps, switch windows and check your next appointment without leaving your desktop. Dockhaven can replace the Windows taskbar or run alongside it. The installer includes the .NET runtime.

## Features

### Dock

Drag an app onto the dock to pin it. Hover to magnify icons and preview windows. Move running apps as a group without rearranging your pins.

<p align="center">
  <img src="docs/media/dock.webp" alt="Icons grow under the pointer as it travels across the dock, then the dock moves to each screen edge" width="640" />
</p>

Choose any screen edge. The dock scales to fit, keeps maximized windows clear and supports smart auto-hide and 20 window open and close animations, the Genie among them.

Icons show how many Windows notifications an app has waiting (up to 99, then 99+). Right-click an icon for **Always on top**, **End process…** and window placement. Scroll over an icon to cycle through that app's windows. Turn on Settings, Drop on dock items to open files by dropping them on an icon; this works on every display's dock. **Keep awake** (30 minutes, 1 or 2 hours, or until turned off, optionally with the screen on) is in the dock menu and the Control Center.

### Themes and live wallpaper

Choose a light or dark theme, adjust glass opacity and use a still image or video as your wallpaper. Pick one of 30 dock effects, from rain, snow and aurora to koi fish, a lava lamp and a city at night. Video wallpaper and effects pause while a full-screen app is in front.

Each virtual desktop can have its own wallpaper (a picture or a video). The theme can follow sunrise and sunset, take its accent colour from your wallpaper, or come from a theme file ([format](docs/THEME_FILES.md)).

Import your own videos into a wallpaper library, give each display its own file with Fill, Fit or Span, and rotate them in playlists: [illustrated walkthrough](docs/wallpaper-walkthrough.md).

<p align="center">
  <img src="docs/media/themes.webp" alt="Theme palettes, animated wallpaper and dock effects including rain and fireworks" width="640" />
</p>

### Widgets

Put widgets on the dock or a top bar. You can also arrange desktop widgets on a grid or place them freely.

<p align="center">
  <img src="docs/media/widgets.webp" alt="Desktop widgets showing clocks in three cities, a weather forecast, focus timer and stopwatch" width="640" />
</p>

- **Plan your day** with weather, world clocks (any city, region or country), calendar, to-do lists, notes, reminders and timers.
- **Monitor your PC** with battery, CPU, RAM, VRAM, network and per-app volume controls.
- **Work with files** using clipboard history with OCR, the file shelf and mapped network drives. Enable Eject USB to see it when a removable drive is available.
- **Manage your workspace** with virtual desktops, quick controls and the notification center.

### Start launcher

Open your pinned apps or search the app grid.

<p align="center">
  <img src="docs/media/launcher.webp" alt="Start launcher with pinned apps, a search for Calculator and the Quick Search shortcut" width="640" />
</p>

Press **Alt+Shift+Space** for Quick Search. Find apps and files, run calculations, or open any Windows Settings page, Control Panel item or tool (Power Options, Programs and Features, Device Manager, Environment variables and about 100 more, in your language). Type a keyword and words to search the web: `g cats`, `yt lofi`, `w Tigris` (add your own in Settings, General). Lock, sleep, hibernate, sign out, restart, shut down and empty the Recycle Bin are there too; the ones that close work or delete ask first.

### Workspaces and plugins

Save the windows you have open as a workspace (programs with their display, place and size) and open the set again with one click from the dock menu, the Start menu or Quick Search. Small JSON plugins can add Quick Search rows; each is off until you enable it ([plugin guide](docs/PLUGIN_SDK.md)).

### Alt+Tab switcher

Choose **Flip 3D**, **Cover Flow**, **Carousel**, **Fan**, **Stack** or **Grid overview**. The switcher includes minimized windows and uses high-resolution previews when Windows provides them.

<p align="center">
  <img src="docs/media/switcher.webp" alt="The same set of sample windows shown in all six Alt+Tab layouts" width="640" />
</p>

Tap Alt+Tab to jump to the previous window. Use the arrow keys, Tab, mouse wheel or clicks to navigate. Press Esc to cancel.

### Music and synced lyrics

Control playback from the dock or a desktop widget. When synced lyrics are available, follow them on the dock or desktop.

#### Lyrics

Lyrics work for any player Windows reports (Spotify, a browser playing YouTube or YouTube Music, desktop players). They are off on a new install and ask once. Order of the search: a `.lrc` file in your Music folder (nothing leaves the PC), then the copy kept on this PC, then [LRCLIB](https://lrclib.net), the free community lyrics library. Only the title, artist, album and length of the song that is playing go to LRCLIB, and nothing is sent while lyrics are off. YouTube titles are cleaned first ("Artist - Song (Official Video) [4K]" becomes the song and the artist). Settings, Lyrics has the switch, the timing offset per song and a button that clears the kept lyrics (up to 50 MB) and the song history. The songs you played (title, artist, player, cover) are kept on this PC for 30 days (up to 200 songs, 10 MB), never in a settings backup, so the music card and desktop music widget can offer them again after a restart. Lyrics come from LRCLIB and its contributors; thank you to the LRCLIB project.

<p align="center">
  <img src="docs/media/music.webp" alt="Media controls with sample album art, synchronized lyrics and the expanded top island" width="640" />
</p>

### Top island

The optional island shows the time, current track, notifications and battery at the top of your screen. Hover to reveal playback and volume controls. It is off by default (Settings, Widgets, Live activities in the island). While on, it also shows up to three live cards, such as the focus timer and countdowns; Alt+Shift+D, then I, moves the keyboard into it.

### Prayer times
Shia (Ja'fari / Leva Institute Qum, University of Tehran) and Sunni (Muslim World League, Umm al-Qura, Egyptian, ISNA, Karachi, with the Hanafi Asr option) methods, Hijri date, Qibla direction, reminders and an azan at Dhuhr and Maghrib.

### Accessibility
Buttons, boxes, widget tiles and app icons have names for screen readers such as Narrator, and the keyboard reaches them: `Alt+Shift+D` puts the arrow keys and Tab on the dock, Enter and Space open things, the volume slider answers the arrow keys, and the All apps grid reads out each icon you reach. See [docs/ACCESSIBILITY.md](docs/ACCESSIBILITY.md) for the list and how to test it with Narrator.

### New in 1.2.0
- **Theme Studio** (Settings, Appearance) with live preview on the real dock, undo, a contrast check that blocks unreadable looks, and **8 new themes** (4 dark, 4 light).
- **Tray icon rules**: show an icon always, only in the list, or only when it changes; search the background apps.
- **Dock layout**: spacers and separator lines, and five running-app marks (dot, line, glow, one dot per window, none).
- **Dock click actions**: middle-click and Shift+click on an icon open a new window. (The Settings rows to choose other actions were removed before release; the code for them is still there.)
- **Ramadan mode**: time to iftar and imsak and the fasting day on the island. It asks once when Ramadan starts. (The own-dua text box was removed before release.)
- **Your own azan file** (mp3, wav or m4a).
- **Music**: lyrics in every language (a local `.lrc` file first, then LRCLIB), word-by-word highlight, a one-line lyric on the card and the island, a timing offset per song, clickable recent songs kept for 30 days, and ten player looks (card, vinyl, cassette, CD, old radio, equalizer bars, wave ring, gramophone, reel-to-reel, MP3 player).
- **Quiet mode and notification styles**: no banners or sound (the Notification Center still collects them) from Control Center, the dock menu, Quick Search, an optional shortcut, a schedule, or by itself while a full-screen app is in front; one-line banners; hide message text.
- **Standby**: a full-screen clock, weather, next prayer, now playing and lyric line for a charging PC (optional automatic start).
- **Reminders and tools**: Coffee/Tea time with a daily goal, a color picker with pinned swatches and a contrast check, a voice memo with pause, level and .m4a, and a currency converter that works offline and takes your own rate.
- **Windows behave**: the docks on extra displays reserve their own edge so maximized windows stop at them (the main full dock reserves its strip only while it replaces the Windows taskbar), Alt+Tab shows rounded windows with their names, Bluetooth shows paired devices and batteries, and Windows screenshots include the dock.
- **Dock and clocks** now include 30 dock effects, 20 window animations, customizable Start, All apps and Notifications icons, and a world clock with offline search.
- **Velopack setup and updates** add per-user installation, smaller delta downloads, and an upgrade bridge for older Inno installs. Automatic updates start enabled. Both update switches are in **Settings → App options → Updates**.

See the [full changelog](CHANGELOG.md#120-2026-12-17) for the changes, fixes and removals in 1.2.0.

### Size and resource use

The unsigned Velopack installer measured 96.0 MiB and the Inno bridge measured 81.2 MiB. On the test PC, the default profile started in 1.42 s and used 31.7 MiB working set, 0.02% CPU and 0.03% GPU in the idle release-gate sample. See the [test report](docs/test-report-1.2.0.md#passing-release-gate) for the test conditions.

### Clock styles
Settings, then the clock options, pick a look and watch the preview: **Flip clock**, **Glass analog**, **Neon** (dimmer at night), **Arabic digits** (Naskh or Kufi font, Arabic-Indic numerals), **Progress ring** (fills with the minutes), **Big hour, small minutes** and **Retro LCD**. Every look has a color, a size, a font and a shadow switch, and follows the 12/24-hour and seconds settings. Animations follow Windows' animation setting and a timer runs once a second only while seconds are shown. Narrator reads the time.

### Everything else
- 40 languages, searchable in Settings and shown in their own names: English, Arabic (RTL), Turkish, Spanish, French, German, Portuguese, Russian, Persian (RTL), Urdu (RTL), Hindi, Indonesian, Chinese (Simplified), Japanese, Korean, Chinese (Traditional), Italian, Dutch, Polish, Ukrainian, Vietnamese, Thai, Hebrew (RTL), Malay, Bangla, Tamil, Swedish, Danish, Norwegian Bokmål, Finnish, Czech, Slovak, Romanian, Hungarian, Greek, Bulgarian, Croatian, Serbian (Latin), Slovenian and Lithuanian. **Russian was reviewed by a native speaker ([@aerewjk](https://github.com/aerewjk)); every other language except English, Arabic and Turkish is machine translated and needs native review**; [corrections are welcome](CONTRIBUTING.md#translations).
- The dock owns the volume keys, with its own volume card instead of the Windows pop-up.
- Weather from [Open-Meteo](https://open-meteo.com) with [MET Norway](https://api.met.no) as an automatic backup. No API key.
- Phone link: send files over your Wi-Fi with a QR code.
- Settings backup and restore, battery saver mode, and a **Recovery** tool that puts the Windows taskbar back if anything goes wrong.
- In-app update check ([see Updates](#updates)).

## Install

Download `tigrisloop.Dockhaven-win-Setup.exe` from the [releases page](https://github.com/tigrisloop/dockhaven/releases/latest). Setup installs for your Windows account without an administrator prompt. It includes the .NET runtime and adds Start menu shortcuts for Dockhaven and Dockhaven Recovery. The first launch on a fresh profile offers to start Dockhaven at sign-in and replace the Windows taskbar. Both choices start selected and can be changed in Settings.

Run the installer with `--silent` for unattended installation without opening Dockhaven. Use the default install location. To uninstall, open **Settings → Apps → Installed apps**. Uninstall restores the taskbar and keeps your settings and data in `%LocalAppData%\Dockhaven`.

**Requirements** are 64-bit Windows 11 or Windows 10 version 2004 or later. On Windows 10, Dockhaven uses simpler glass without the Windows 11 system backdrop or rounded corners. See [Testing on Windows 10](CONTRIBUTING.md#testing-on-windows-10) to report an issue.

**WinGet** is pending review for `tigrisloop.Dockhaven`. The release installer is available directly from GitHub. See [the WinGet notes](docs/WINGET.md).

Windows SmartScreen may warn about unsigned builds. See [Code signing](docs/CODE_SIGNING.md).

### Updates

Open **Settings → About Dockhaven → Check for updates** to check manually. With either update switch on, Dockhaven checks GitHub after 20 seconds and every six hours. Turn off **Update notifications** and **Install updates automatically** to disable background requests. Automatic updates wait until Dockhaven can restart safely. GitHub supplies the size and SHA-256 for downloads. See [SECURITY.md](SECURITY.md).

During the 1.2.x transition, older Inno installs receive `Dockhaven-Setup-<version>.exe` through their existing updater. A per-user Inno install then moves to Velopack and keeps its startup and taskbar choices. All-users and portable copies show instructions for installing the new per-user edition.

## Built with

| | |
| --- | --- |
| Language | **C#** (nullable reference types on) and **XAML** |
| UI framework | **WPF** on **.NET 10** (`net10.0-windows`), Windows 11 x64 |
| Windows integration | Win32 / DWM interop (P/Invoke), Windows media sessions, WMI |
| Libraries | [Microsoft.Web.WebView2](https://www.nuget.org/packages/Microsoft.Web.WebView2) (live wallpaper), [System.Management](https://www.nuget.org/packages/System.Management), [QRCoder](https://www.nuget.org/packages/QRCoder) |
| Packaging | [Velopack](https://docs.velopack.io/) with a self-contained Windows payload. Inno Setup 6 builds the temporary upgrade bridge. |
| Tooling | GitHub Actions (build, release) and CodeQL code scanning (GitHub default setup), Python helper scripts in `tools/` for translations (`translate.py`, `translate_readme.py`, `check_lang.py`), xUnit unit tests in `Tests/` |

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows.

```powershell
dotnet build -c Release
dotnet tool restore
dotnet publish -c Release -p:PublishProfile=WindowsInstaller -p:PublishSingleFile=false -p:EnableCompressionInSingleFile=false -o publish
pwsh -File tools/pack-velopack.ps1 -Version 1.2.0 -PublishDirectory publish -ReleaseDirectory artifacts/velopack
```

For the bridge, publish with the `WindowsInstaller` profile's default single-file settings and compile `installer/Dockhaven.iss` with Inno Setup 6.6 or later. Use absolute paths for `/DSourceDir` and `/DOutDir`.

### Tests

Unit tests (xUnit) cover the calculator, Hijri dates, Qibla, the prayer-time reply parser, the shortcut safety rules, plural rules, the language list and the screen-reader names of every widget. `python tools/check_lang.py` checks all 40 translation files. They need no internet and do not touch your mouse. CI runs them on every push and pull request:

```powershell
dotnet test Tests/Dockhaven.Tests.csproj -c Release
```

The app also has a built-in end-to-end check that opens real windows (leave the mouse alone while it runs):

```powershell
Start-Process .\Dockhaven.exe -ArgumentList '--check "C:\Temp\dockhaven-check.txt"' -Wait
```

The report ends with `PASS all checks` when everything works. Some checks need an internet connection.

### Releasing

Set the version in `Dockhaven.csproj`, `installer/Dockhaven.iss` and the packaging example above, commit, then tag and push (the tag must match the version and point at a commit on `main`):

```powershell
git tag -a v1.2.0 -m "Dockhaven 1.2.0"
git push origin main v1.2.0
```

The [release workflow](.github/workflows/release.yml) verifies the tag and updater, builds both installers, and publishes them together after uploading the assets.

## Privacy and security

- Settings live in `%LOCALAPPDATA%\Dockhaven`. There is **no telemetry** and no account.
- Open **About → Report an issue** to preview a public GitHub issue draft with your Dockhaven version, your Windows build and, if the dock ever stopped answering, a fixed word for what it was doing and the date of that. You can opt in to saving the last crash code locally and choose whether to include it in each draft. You submit the issue on GitHub.
- The optional **AI limits** widget is off until you allow it in Settings. When on, it only *reads* Claude Code's and OpenCode's local sign-in files and sends that key to its own provider. It never writes to those files.
- Shared backups are treated as untrusted: restoring one drops scripts, network programs and command lines from shortcuts, and a backup you export leaves out your note text and calendar link.
- Phone link only accepts connections from your local network, and files sent from a phone that look like programs get `.txt` added.
- Network requests: Open-Meteo, MET Norway and Aladhan (weather and prayer times for the city you choose), place-name lookup (what you type in the city search; the world clock sends it only when its built-in list has no good match or you press "Search online too"), GitHub (update checks), api.frankfurter.dev (the day's table of exchange rates, at most once a day, only while a currency widget is shown or after you type a currency in Quick Search; nothing you type is sent), Nager.Date (public holidays: the country you choose and the year, only after you choose one), YouTube (the title and artist of a recent browser song when you click it and its address is not known, and the small pictures of the browser playlist on the music card), and LRCLIB (the title, artist, album and length of the song that is playing, only after you allow lyrics once; nothing is sent while lyrics are off).
- Live glass draws the desktop and the windows behind the dock into a small blurred picture in memory. It is never saved or sent. The optional shortcuts (color picker, quiet mode, Standby) are off until you switch them on.
- Mars (AI actions on selected text: select, press Ctrl+Alt+Space, pick an action) and the MCP server are off by default. Mars is set up in Settings, Mars. It sends only the text you selected, read from the screen or typed into its chat, only after you pick an action or press Send, to the provider you chose (Ollama or LM Studio on your PC, or OpenAI, Anthropic or Gemini with your own key), and says when the text leaves the PC. With nothing selected it offers to read text from a part of the screen or to chat, and it can read answers aloud with the voices Windows has. Voice input is offline and optional: after you download Local Whisper (whisper.cpp and one model) in Settings, a microphone button types what you say into the chat or follow-up field; your voice stays on the PC. Keys are stored encrypted on this PC, one per host, and are not in backups. A restored backup never switches either one on.
- Found a vulnerability? Please read [SECURITY.md](SECURITY.md) and report it privately.

## Code signing policy

Releases are not signed yet, so Windows SmartScreen can warn on the first run. [Code signing](docs/CODE_SIGNING.md) says how the release signs once a certificate is in place.

- **What gets signed:** Dockhaven's programs and installers, including the updater and launcher that Velopack puts into them. `QRCoder.dll` and `Velopack.dll`, libraries of other projects, are left as they are.
- **Team:** committer, reviewer and release approver: [tigrisloop](https://github.com/tigrisloop).
- **Privacy:** there is no telemetry and no account. What Dockhaven sends over the network, and when, is listed under [Privacy and security](#privacy-and-security).

## The Shia azan

Dockhaven ships a CC0 (public domain) azan recording. If you have a Shia azan recording you have the right to use, copy it to `%LOCALAPPDATA%\Dockhaven\azan-shia.mp3` and Dockhaven plays it for the Shia methods.

## Logo

**Harbor D** folds a ribbon of glass into the first letter of Dockhaven. Its lower edge forms a shelf for a single app tile, echoing the way icons lift as you move across the dock.

The wordmark sits on navy `#08132C`. The glass blends sky blue `#6FB8FF`, violet `#7C5CF2` and a rose highlight `#F0629E`. [Download the Harbor D banner](docs/images/harbor-d.png)

The Windows app, installer and shortcuts use the Harbor D icon; Dockhaven Recovery uses the same D on a rose tile. [Windows icon](Assets/Dockhaven.ico) · [Recovery icon](Assets/DockhavenRecovery.ico) · [Icon PNGs](docs/images/icons)

## Contributing

Dockhaven is built in the open and **everyone is welcome to help**, with or without code.

- **Try it and report what you find.** Different monitors, scaling and languages are the most useful tests.
- **Fix a translation.** 36 languages are machine translated and need a native speaker. Editing one JSON file on GitHub is enough.
- **Pick a starter task.** See [good first issue](https://github.com/tigrisloop/dockhaven/labels/good%20first%20issue) and [help wanted](https://github.com/tigrisloop/dockhaven/labels/help%20wanted).
- **Ask or share ideas** in [Discussions](https://github.com/tigrisloop/dockhaven/discussions).
- **Star the repo** and tell a friend: it helps other people find Dockhaven.

### Help wanted

| Task | Skills | Issue |
|---|---|---|
| Try Dockhaven on Windows 10 and report what works | Any Windows 10 PC | [#8](https://github.com/tigrisloop/dockhaven/issues/8) |
| Test 3+ displays, portrait and mixed scaling | Several monitors | [#7](https://github.com/tigrisloop/dockhaven/issues/7) |
| Review the machine-translated languages | Native speaker, no code | [#6](https://github.com/tigrisloop/dockhaven/issues/6) |
| Add more Appearance themes | XAML | [#13](https://github.com/tigrisloop/dockhaven/issues/13) |
| Find a freely licensed Shia azan recording | Licensing, audio | [#14](https://github.com/tigrisloop/dockhaven/issues/14) |
| Code signing for releases (SmartScreen) | Signing, CI | [#11](https://github.com/tigrisloop/dockhaven/issues/11) |
| Publish Dockhaven to winget | Submitted for WinGet community review | [#10](https://github.com/tigrisloop/dockhaven/issues/10) |

Read [CONTRIBUTING.md](CONTRIBUTING.md) to get set up in a few minutes, and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for a map of the code. Please follow the [Code of Conduct](CODE_OF_CONDUCT.md).

## License

[MIT](LICENSE). Copyright (c) 2026 Created by **Abbas Abdulkareem - IT Engineer and Vibe Coder**. Third-party material is listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

Mars is adapted from [Orbit](https://github.com/Yasine8710/orbit) by Yasine8710 (MIT).
