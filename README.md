<div align="center">

<img src="docs/images/logo.png" alt="Dockhaven logo" width="160" />

# Dockhaven

**A frosted-glass dock, widget bar and Start launcher for Windows 11.**

Free · open source · no account · no telemetry

[![Build](https://github.com/tigrisloop/dockhaven/actions/workflows/build.yml/badge.svg)](https://github.com/tigrisloop/dockhaven/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/tigrisloop/dockhaven?sort=semver)](https://github.com/tigrisloop/dockhaven/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![Platform](https://img.shields.io/badge/platform-Windows%2011%20x64-0078D4)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)
[![Stars](https://img.shields.io/github/stars/tigrisloop/dockhaven?style=flat)](https://github.com/tigrisloop/dockhaven/stargazers)
[![Issues](https://img.shields.io/github/issues/tigrisloop/dockhaven)](https://github.com/tigrisloop/dockhaven/issues)
[![PRs welcome](https://img.shields.io/badge/PRs-welcome-brightgreen.svg)](CONTRIBUTING.md)

[Download](https://github.com/tigrisloop/dockhaven/releases/latest) · [Features](#features) · [Install](#install) · [Build](#build-from-source) · [Security](SECURITY.md) · [Contributing](CONTRIBUTING.md)

<img src="docs/images/dock.png" alt="The Dockhaven dock with apps and widgets" width="760" />

</div>

**Read this page in your language** (short, machine-translated versions; corrections are welcome): [Türkçe](docs/readme/README.tr.md) · [العربية](docs/readme/README.ar.md) · [Español](docs/readme/README.es.md) · [Français](docs/readme/README.fr.md) · [Deutsch](docs/readme/README.de.md) · [Русский](docs/readme/README.ru.md) · [فارسی](docs/readme/README.fa.md) · [اردو](docs/readme/README.ur.md) · [हिन्दी](docs/readme/README.hi.md) · [Bahasa Indonesia](docs/readme/README.id.md) · [中文](docs/readme/README.zh.md) · [Português](docs/readme/README.pt.md) · [日本語](docs/readme/README.ja.md) · [한국어](docs/readme/README.ko.md) · [繁體中文](docs/readme/README.zh-TW.md) · [Italiano](docs/readme/README.it.md) · [Nederlands](docs/readme/README.nl.md) · [Polski](docs/readme/README.pl.md) · [Українська](docs/readme/README.uk.md) · [Tiếng Việt](docs/readme/README.vi.md) · [ไทย](docs/readme/README.th.md) · [עברית](docs/readme/README.he.md) · [Bahasa Melayu](docs/readme/README.ms.md) · [বাংলা](docs/readme/README.bn.md) · [தமிழ்](docs/readme/README.ta.md) · [Svenska](docs/readme/README.sv.md) · [Dansk](docs/readme/README.da.md) · [Norsk bokmål](docs/readme/README.nb.md) · [Suomi](docs/readme/README.fi.md) · [Čeština](docs/readme/README.cs.md) · [Slovenčina](docs/readme/README.sk.md) · [Română](docs/readme/README.ro.md) · [Magyar](docs/readme/README.hu.md) · [Ελληνικά](docs/readme/README.el.md) · [Български](docs/readme/README.bg.md) · [Hrvatski](docs/readme/README.hr.md) · [Srpski](docs/readme/README.sr-Latn.md) · [Slovenščina](docs/readme/README.sl.md) · [Lietuvių](docs/readme/README.lt.md)

**[Watch the 27-second launch film](docs/media/dockhaven-launch.mp4)**

## Why Dockhaven

Dockhaven replaces the Windows taskbar with a polished, macOS-style dock and puts the everyday widgets you need (music, weather, clock, battery, clipboard, notes, prayer times) inside it. It is a single self-contained app: no .NET install, no account, no telemetry.

## Features

### Dock
- Dock on any screen edge, with icon magnification, running-app indicators, window previews, a Genie minimize effect, drag-and-drop pinning and smart auto-hide.
- Can replace the Windows taskbar, keeps maximized windows above it, and scales the whole dock to fit the screen.
- A movable **Running apps** section keeps your pinned icons where you put them.
- Frosted-glass look over a still or **live (video) wallpaper**, light and dark themes, and a realistic effects layer (rain, snow, stars, fireflies, fireworks, confetti).
- Live wallpaper and decorative effects pause while a fullscreen app is in front and resume when you leave it.

### Widgets
Media player with synced lyrics, weather, clock and world clocks, battery, CPU / RAM / VRAM, volume and per-app volume, quick controls, calendar, to-do, notes, clipboard history with OCR, timers, file shelf, virtual desktops, notification centre and more. **Network Drives** lists mapped network drives. **Eject USB** appears when the widget is enabled and Dockhaven detects an ejectable USB drive. Widgets live in the dock or a top bar.

### Start launcher
The taller launcher gives you a pinned-app grid, app search, quick shortcuts and a recent-apps view you can enable in Settings.

**Quick Search** (`Alt+Shift+Space`) finds apps, files and Windows actions such as Device Manager, Bluetooth and Display settings. It also handles calculations.

### Files preview

Select a file in Dockhaven Files and press Space to preview supported images, plain text, the first page of a PDF, or audio and video. Use the arrow keys to move between files and Esc to close the preview. Media playback starts when you select **Play**.

### Alt+Tab switcher
Choose **Flip 3D**, **Cover Flow**, **Carousel**, or **Grid overview** in Alt+Tab settings. The switcher lists eligible windows, including minimized windows, and uses higher-resolution previews where Windows provides them. A quick tap jumps to the previous window. Use the arrow keys, Tab, mouse wheel or clicks to navigate, and Esc to cancel.

<p align="center">
  <img src="docs/images/switcher-flip.png" alt="Flip 3D" width="31%" />
  <img src="docs/images/switcher-coverflow.png" alt="Cover Flow" width="31%" />
  <img src="docs/images/switcher-carousel.png" alt="Carousel" width="31%" />
</p>

### Top island
An optional pill at the top of the screen with the clock, the song playing, notifications and battery. Point at it to open the player controls and the volume.

<p align="center">
  <img src="docs/images/island.png" alt="Top island" height="60" />
  <img src="docs/images/island-open.png" alt="Top island open" height="160" />
</p>

### Prayer times
Shia (Ja'fari / Leva Institute Qum, University of Tehran) and Sunni (Muslim World League, Umm al-Qura, Egyptian, ISNA, Karachi, with the Hanafi Asr option) methods, Hijri date, Qibla direction, reminders and an azan at Dhuhr and Maghrib.

### Accessibility
Buttons, boxes, widget tiles and app icons have names for screen readers such as Narrator, and the keyboard reaches them: `Alt+Shift+D` puts the arrow keys and Tab on the dock, Enter and Space open things, the volume slider answers the arrow keys, and the All apps grid reads out each icon you reach. See [docs/ACCESSIBILITY.md](docs/ACCESSIBILITY.md) for the list and how to test it with Narrator.

### Everything else
- 40 languages, searchable in Settings and shown in their own names: English, Arabic (RTL), Turkish, Spanish, French, German, Portuguese, Russian, Persian (RTL), Urdu (RTL), Hindi, Indonesian, Chinese (Simplified), Japanese, Korean, Chinese (Traditional), Italian, Dutch, Polish, Ukrainian, Vietnamese, Thai, Hebrew (RTL), Malay, Bangla, Tamil, Swedish, Danish, Norwegian Bokmål, Finnish, Czech, Slovak, Romanian, Hungarian, Greek, Bulgarian, Croatian, Serbian (Latin), Slovenian and Lithuanian. **Russian was reviewed by a native speaker ([@aerewjk](https://github.com/aerewjk)); every other language except English, Arabic and Turkish is machine translated and needs native review**; [corrections are welcome](CONTRIBUTING.md#translations).
- The dock owns the volume keys, with its own volume card instead of the Windows pop-up.
- Weather from [Open-Meteo](https://open-meteo.com) with [MET Norway](https://api.met.no) as an automatic backup. No API key.
- Phone link: send files over your Wi-Fi with a QR code.
- Settings backup and restore, battery saver mode, and a **Recovery** tool that puts the Windows taskbar back if anything goes wrong.
- In-app update check ([see Updates](#updates)).

## Install

Download the self-contained installer from the [Releases page](https://github.com/tigrisloop/dockhaven/releases/latest). It installs for your Windows user account, adds Start menu shortcuts and an uninstaller, and can start with Windows.

**Requirements:** Windows 11, 64-bit. Windows 10 is not supported yet; testers can follow [Testing on Windows 10](CONTRIBUTING.md#testing-on-windows-10).

**winget:** the manifest for `tigrisloop.Dockhaven` 1.1.1 is ready in [`winget/`](winget) and waits for submission to the winget community repository ([docs/WINGET.md](docs/WINGET.md)); until then use the installer above.

> **SmartScreen:** the builds are not code-signed yet (the plan is in [docs/CODE_SIGNING.md](docs/CODE_SIGNING.md)), so Windows may show "Windows protected your PC". Choose **More info → Run anyway**. You can verify a download against the SHA-256 checksums that GitHub shows for each release asset, or build from source.

On a fresh profile the installer offers to replace the Windows taskbar. You can change it any time under **Settings → App options → Replace the Windows taskbar**. To restore the Windows taskbar manually, run **Dockhaven Recovery**.

### Updates

Installed copies check GitHub 20 seconds after startup and every 6 hours, and from **Settings → About Dockhaven → Check for updates**. Each new release is announced once (turn this off in **Settings → App options → Updates**). Dockhaven asks before downloading unless you switch on **Install updates automatically** (off by default; skipped while a full-screen app is in front). It verifies the installer's SHA-256, then closes and runs it. Once the package is listed in winget, `winget upgrade tigrisloop.Dockhaven` also works. Update a locally built portable copy by replacing its files while Dockhaven is closed.

## Built with

| | |
| --- | --- |
| Language | **C#** (nullable reference types on) and **XAML** |
| UI framework | **WPF** on **.NET 10** (`net10.0-windows`), Windows 11 x64 |
| Windows integration | Win32 / DWM interop (P/Invoke), Windows media sessions, WMI |
| Libraries | [Microsoft.Web.WebView2](https://www.nuget.org/packages/Microsoft.Web.WebView2) (live wallpaper), [System.Management](https://www.nuget.org/packages/System.Management), [QRCoder](https://www.nuget.org/packages/QRCoder) |
| Packaging | [Inno Setup 6](https://jrsoftware.org/isinfo.php) installer, self-contained single-file publish |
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
ISCC.exe /DAppVersion=1.1.1 "/DSourceDir=<publish folder>" "/DOutDir=<output folder>" installer\Dockhaven.iss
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
git tag -a v1.1.1 -m "Dockhaven 1.1.1"
git push origin main v1.1.1
```

The [release workflow](.github/workflows/release.yml) compiles the installer from the self-contained build, runs the updater checks, and uploads the installer to GitHub Releases. For a local portable copy, keep `Dockhaven.exe` and `Dockhaven Recovery.exe` together from the same build.

## Privacy and security

- Settings live in `%LOCALAPPDATA%\Dockhaven`. There is **no telemetry** and no account.
- The optional **AI limits** widget is off until you allow it in Settings. When on, it only *reads* Claude Code's and OpenCode's local sign-in files and sends that key to its own provider. It never writes to those files.
- Shared backups are treated as untrusted: restoring one drops scripts, network programs and command lines from shortcuts, and a backup you export leaves out your note text and calendar link.
- Phone link only accepts connections from your local network, and files sent from a phone that look like programs get `.txt` added.
- Network requests: Open-Meteo, MET Norway and Aladhan (weather and prayer times for the city you choose), place-name lookup, and GitHub (update checks).
- Found a vulnerability? Please read [SECURITY.md](SECURITY.md) and report it privately.

## The Shia azan

Dockhaven ships a CC0 (public domain) azan recording. If you have a Shia azan recording you have the right to use, copy it to `%LOCALAPPDATA%\Dockhaven\azan-shia.mp3` and Dockhaven plays it for the Shia methods.

## Logo

The Dockhaven mark is a continuous-corner (squircle) app icon: a glass dock with the middle icon magnified, the same motion the app is known for. Its gradient (blue `#6FB8FF`, violet `#7C5CF2`, pink `#F0629E`) is the app's accent palette. It is original artwork released under the project's MIT licence.

<p align="center">
  <img src="docs/images/logo.png" alt="Dockhaven logo, 1024 px" width="140" />
</p>

Source files: [`docs/images/logo.svg`](docs/images/logo.svg) (vector), [`docs/images/logo.png`](docs/images/logo.png) (1024 px) and [`Assets/Dockhaven.ico`](Assets/Dockhaven.ico) (16 to 256 px, used by the app and installer).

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
| Publish Dockhaven to winget | Manifest is ready, needs a submission | [#10](https://github.com/tigrisloop/dockhaven/issues/10) |

Read [CONTRIBUTING.md](CONTRIBUTING.md) to get set up in a few minutes, and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for a map of the code. Please follow the [Code of Conduct](CODE_OF_CONDUCT.md).

## License

[MIT](LICENSE). Copyright (c) 2026 Created by **Abbas Abdulkareem - IT Engineer and Vibe Coder**. Third-party material is listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
