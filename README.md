<div align="center">

<h1>
  <img src="docs/images/harbor-d.png" alt="Dockhaven" width="800" />
</h1>

**Dockhaven brings a frosted-glass dock, widgets and a Start launcher to Windows 11.**

Free · open source · no account · no telemetry

[![Build](https://github.com/tigrisloop/dockhaven/actions/workflows/build.yml/badge.svg)](https://github.com/tigrisloop/dockhaven/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/tigrisloop/dockhaven?sort=semver)](https://github.com/tigrisloop/dockhaven/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![Platform](https://img.shields.io/badge/platform-Windows%2011%20x64-0078D4)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)
[![Stars](https://img.shields.io/github/stars/tigrisloop/dockhaven?style=flat)](https://github.com/tigrisloop/dockhaven/stargazers)
[![Issues](https://img.shields.io/github/issues/tigrisloop/dockhaven)](https://github.com/tigrisloop/dockhaven/issues)
[![PRs welcome](https://img.shields.io/badge/PRs-welcome-brightgreen.svg)](CONTRIBUTING.md)

Published Dockhaven 1.2.0 · **[Windows installer (Install or Portable)](https://github.com/tigrisloop/dockhaven/releases/download/v1.2.0/Dockhaven-Setup-1.2.0.exe)** · [All releases](https://github.com/tigrisloop/dockhaven/releases)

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

Choose any screen edge. The dock scales to fit, keeps maximized windows clear and supports smart auto-hide and a Genie minimize animation.

Icons show how many Windows notifications an app has waiting (up to 99, then 99+). Right-click an icon for **Always on top**, **End process…** and window placement. Scroll over an icon to cycle through that app's windows. Turn on Settings, Drop on dock items to open files by dropping them on an icon; this works on every display's dock. **Keep awake** (30 minutes, 1 or 2 hours, or until turned off, optionally with the screen on) is in the dock menu and the Control Center.

### Themes and live wallpaper

Choose a light or dark theme, adjust glass opacity and use a still image or video as your wallpaper. Add rain, snow, stars, fireflies, rays, fireworks, confetti, bubbles or comets. Video wallpaper and effects pause while a full-screen app is in front.

Ten built-in 3D scenes (northern lights, ocean, mountains, neon sunset and more) run as live wallpapers, and each virtual desktop can have its own. The theme can follow sunrise and sunset, take its accent colour from your wallpaper, or come from a theme file ([format](docs/THEME_FILES.md)).

Import your own videos into a wallpaper library, give each display its own file with Fill, Fit or Span, and rotate them in playlists: [illustrated walkthrough](docs/wallpaper-walkthrough.md).

<p align="center">
  <img src="docs/media/themes.webp" alt="Theme palettes, animated wallpaper and dock effects including rain and fireworks" width="640" />
</p>

### Widgets

Put widgets on the dock or a top bar. You can also arrange desktop widgets on a grid or place them freely.

<p align="center">
  <img src="docs/media/widgets.webp" alt="Desktop widgets showing clocks in three cities, a weather forecast, focus timer and stopwatch" width="640" />
</p>

- **Plan your day** with weather, world clocks, calendar, to-do lists, notes, reminders and timers.
- **Monitor your PC** with battery, CPU, RAM, VRAM, network and per-app volume controls.
- **Work with files** using clipboard history with OCR, the file shelf and mapped network drives. Enable Eject USB to see it when a removable drive is available.
- **Manage your workspace** with virtual desktops, quick controls and the notification center.

### Start launcher

Open your pinned apps, search the app grid or turn on recent apps in Settings.

<p align="center">
  <img src="docs/media/launcher.webp" alt="Start launcher with pinned apps, a search for Calculator and the Quick Search shortcut" width="640" />
</p>

Press **Alt+Shift+Space** for Quick Search. Find apps and files, run calculations, or open any Windows Settings page, Control Panel item or tool (Power Options, Programs and Features, Device Manager, Environment variables and about 100 more, in your language). Type a keyword and words to search the web: `g cats`, `yt lofi`, `w Tigris` (add your own in Settings, General). Lock, sleep, hibernate, sign out, restart, shut down and empty the Recycle Bin are there too; the ones that close work or delete ask first.

### Files preview

Select a file in Dockhaven Files and press Space to preview supported images, plain text, the first page of a PDF, or audio and video. Use the arrow keys to move between files and Esc to close the preview. Media playback starts when you select **Play**.

### Workspaces and plugins

Save the windows you have open as a workspace (programs with their display, place and size) and open the set again with one click from the dock menu, the Start menu or Quick Search. Small JSON plugins can add Quick Search rows and a dock panel; each is off until you enable it ([plugin guide](docs/PLUGIN_SDK.md)).

### Alt+Tab switcher

Choose **Flip 3D**, **Cover Flow**, **Carousel**, **Fan**, **Stack** or **Grid overview**. The switcher includes minimized windows and uses high-resolution previews when Windows provides them.

<p align="center">
  <img src="docs/media/switcher.webp" alt="The same set of sample windows shown in all six Alt+Tab layouts" width="640" />
</p>

Tap Alt+Tab to jump to the previous window. Use the arrow keys, Tab, mouse wheel or clicks to navigate. Press Esc to cancel.

### Music and synced lyrics

Control playback from the dock or a desktop widget. When synced lyrics are available, follow them on the dock or desktop.

<p align="center">
  <img src="docs/media/music.webp" alt="Media controls with sample album art, synchronized lyrics and the expanded top island" width="640" />
</p>

### Top island

The optional island shows the time, current track, notifications and battery at the top of your screen. Hover to reveal playback and volume controls.

### Prayer times
Shia (Ja'fari / Leva Institute Qum, University of Tehran) and Sunni (Muslim World League, Umm al-Qura, Egyptian, ISNA, Karachi, with the Hanafi Asr option) methods, Hijri date, Qibla direction, reminders and an azan at Dhuhr and Maghrib.

### Accessibility
Buttons, boxes, widget tiles and app icons have names for screen readers such as Narrator, and the keyboard reaches them: `Alt+Shift+D` puts the arrow keys and Tab on the dock, Enter and Space open things, the volume slider answers the arrow keys, and the All apps grid reads out each icon you reach. See [docs/ACCESSIBILITY.md](docs/ACCESSIBILITY.md) for the list and how to test it with Narrator.

### New in 1.2.0
- **Stage mode** (off by default; hotkey `Alt+Shift+S`, changeable): the window in front sits in the middle, up to six others wait as live thumbnails on one edge. Click one to swap it in, drag one onto the stage to group it. Leaving puts every window back where it was.
- **Voice control** (off by default; `Alt+Shift+V`, then speak): "open", "switch to" or "close" and an app name, "show desktop", "volume up", "volume down", "search". It uses Windows' offline speech recognition with a fixed list of phrases; nothing is recorded or sent. The island shows a microphone while it listens.
- **Theme Studio** (Settings, Appearance) with live preview on the real dock, undo, a contrast check that blocks unreadable looks, and **8 new themes** (4 dark, 4 light).
- **Tray icon rules**: show an icon always, only in the list, or only when it changes; search the background apps.
- **Per-app mute**: a speaker badge on the icon of an app that plays sound; click it to mute that app only.
- **Dock layout**: spacers and separator lines, and five running-app marks (dot, line, glow, one dot per window, none).
- **Dock click actions**: choose what middle-click and Shift, Ctrl or Alt + click do on an icon (new window, open file location, hide, close).
- **Ramadan mode**: time to iftar and imsak and the fasting day on the island, with your own dua text. It asks once when Ramadan starts.
- **Your own azan file** (mp3, wav or m4a).

Everything new is **off until you switch it on** (the click actions use middle-click and Shift+click for "new window" by default). Not in this release: a "recent apps" dock section and the smaller-download work, see the [release notes](docs/release-1.2.0-notes.md).

### Everything else
- 40 languages, searchable in Settings and shown in their own names: English, Arabic (RTL), Turkish, Spanish, French, German, Portuguese, Russian, Persian (RTL), Urdu (RTL), Hindi, Indonesian, Chinese (Simplified), Japanese, Korean, Chinese (Traditional), Italian, Dutch, Polish, Ukrainian, Vietnamese, Thai, Hebrew (RTL), Malay, Bangla, Tamil, Swedish, Danish, Norwegian Bokmål, Finnish, Czech, Slovak, Romanian, Hungarian, Greek, Bulgarian, Croatian, Serbian (Latin), Slovenian and Lithuanian. **Russian was reviewed by a native speaker ([@aerewjk](https://github.com/aerewjk)); every other language except English, Arabic and Turkish is machine translated and needs native review**; [corrections are welcome](CONTRIBUTING.md#translations).
- The dock owns the volume keys, with its own volume card instead of the Windows pop-up.
- Weather from [Open-Meteo](https://open-meteo.com) with [MET Norway](https://api.met.no) as an automatic backup. No API key.
- Phone link: send files over your Wi-Fi with a QR code.
- Settings backup and restore, battery saver mode, and a **Recovery** tool that puts the Windows taskbar back if anything goes wrong.
- In-app update check ([see Updates](#updates)).

## Install

Starting with 1.1.6, the [release setup](https://github.com/tigrisloop/dockhaven/releases/latest) offers both editions on its first page. Both include the .NET runtime and the same dock features. Choose Install or Portable on the first page of the setup.

- **Installer** — Run the setup file to install for your Windows account (no administrator prompt), add Start menu shortcuts and choose whether Dockhaven starts with Windows. To install for all users instead, pick that option when the setup asks (Windows then shows the UAC prompt), or run it with `/ALLUSERS`; `/CURRENTUSER` forces the no-prompt install.
- **Portable** — Run the same `Dockhaven-Setup` file and choose **Portable** on the first page. It only copies `Dockhaven.exe` and `Dockhaven Recovery.exe` to the folder you pick: no registry changes, no shortcuts and no uninstaller. Keep both files together so you can restore the Windows taskbar. For a silent portable copy, run the setup with `/PORTABLE=1 /VERYSILENT /DIR="C:\Tools\Dockhaven"`.

**Requirements:** Windows 11, 64-bit. **Windows 10 (version 2004 or later) is under testing:** it runs the same dock with plainer glass (no Windows 11 backdrop or rounded corners). Reports are welcome: [Testing on Windows 10](CONTRIBUTING.md#testing-on-windows-10).

**WinGet** is pending review for `tigrisloop.Dockhaven` 1.1.4. Use the installer above while [Microsoft's submission is open](https://github.com/microsoft/winget-pkgs/pull/504665).

> **SmartScreen:** the builds are not code-signed yet (the plan is in [docs/CODE_SIGNING.md](docs/CODE_SIGNING.md)), so Windows may show "Windows protected your PC". Choose **More info → Run anyway**. You can verify a download against the SHA-256 checksums that GitHub shows for each release asset, or build from source.

On a fresh profile the installer offers to replace the Windows taskbar. You can change it any time under **Settings → App options → Replace the Windows taskbar**. To restore the Windows taskbar manually, run **Dockhaven Recovery**.

### Updates

Installed copies check GitHub 20 seconds after startup and every 6 hours, and from **Settings → About Dockhaven → Check for updates**. Each new release is announced once (turn this off in **Settings → App options → Updates**). A per-user installation can install updates automatically when you enable **Install updates automatically**. Automatic installation waits for full-screen apps and active file transfers. All-users installations announce the update and wait for you to choose **Check for updates** before requesting administrator permission. Dockhaven verifies the installer’s SHA-256 and waits for setup to be ready before closing. Once the package is listed in winget, `winget upgrade tigrisloop.Dockhaven` also works. To update a portable copy, close Dockhaven and run the new setup file, choose **Portable** and pick the same folder.

## Built with

| | |
| --- | --- |
| Language | **C#** (nullable reference types on) and **XAML** |
| UI framework | **WPF** on **.NET 10** (`net10.0-windows`), Windows 11 x64 |
| Windows integration | Win32 / DWM interop (P/Invoke), Windows media sessions, WMI |
| Libraries | [Microsoft.Web.WebView2](https://www.nuget.org/packages/Microsoft.Web.WebView2) (live wallpaper), [System.Management](https://www.nuget.org/packages/System.Management), [QRCoder](https://www.nuget.org/packages/QRCoder) |
| Packaging | [Inno Setup 6](https://jrsoftware.org/isinfo.php) installer (framework-dependent single-file build; installs the .NET 10 Desktop Runtime only when missing, about 11 MB) |
| Tooling | GitHub Actions (build, release) and CodeQL code scanning (GitHub default setup), Python helper scripts in `tools/` for translations (`translate.py`, `translate_readme.py`, `check_lang.py`), xUnit unit tests in `Tests/` |

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows.

```powershell
dotnet build -c Release
dotnet publish -c Release -p:PublishProfile=WindowsPortable    # self-contained single file
dotnet publish -c Release -p:PublishProfile=WindowsLightweight # needs the .NET 10 Desktop Runtime
```

Build the installer with [Inno Setup 6](https://jrsoftware.org/isinfo.php):

```powershell
ISCC.exe /DAppVersion=1.2.0 "/DSourceDir=<publish folder>" "/DOutDir=<output folder>" installer\Dockhaven.iss
```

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

Set the version in `Dockhaven.csproj`, `installer/Dockhaven.iss` and the `ISCC` line above, commit, then tag and push (the tag must match the version and point at a commit on `main`):

```powershell
git tag -a v1.2.0 -m "Dockhaven 1.2.0"
git push origin main v1.2.0
```

The [release workflow](.github/workflows/release.yml) compiles the installer from the framework-dependent build, runs the updater checks, and publishes the single setup file (installed or portable, chosen on its first page) to GitHub Releases. For a local portable copy, keep `Dockhaven.exe` and `Dockhaven Recovery.exe` together from the same build.

## Privacy and security

- Settings live in `%LOCALAPPDATA%\Dockhaven`. There is **no telemetry** and no account.
- Open **About → Report an issue** to preview a public GitHub issue draft with your Dockhaven version and Windows build. You can opt in to saving the last crash code locally and choose whether to include it in each draft. You submit the issue on GitHub.
- The optional **AI limits** widget is off until you allow it in Settings. When on, it only *reads* Claude Code's and OpenCode's local sign-in files and sends that key to its own provider. It never writes to those files.
- Shared backups are treated as untrusted: restoring one drops scripts, network programs and command lines from shortcuts, and a backup you export leaves out your note text and calendar link.
- Phone link only accepts connections from your local network, and files sent from a phone that look like programs get `.txt` added.
- Network requests: Open-Meteo, MET Norway and Aladhan (weather and prayer times for the city you choose), place-name lookup, and GitHub (update checks).
- Ask AI and the MCP server are off by default. Ask AI sends only the text you see in its preview, after you click Send, to the address you set; the key is stored encrypted on this PC, bound to that address, and is not in backups. A restored backup never switches either one on.
- Found a vulnerability? Please read [SECURITY.md](SECURITY.md) and report it privately.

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
