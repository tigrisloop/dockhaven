# Dockhaven 1.1.6 implementation plan

**Implementation · release candidate built, owner install test pending**

Target release **1.1.6** · Installed baseline **1.1.5** at commit `9773b89`

The roadmap contains **30 selected core items and 31 selected add-ons**. Version 1.1.6 has **17 Must items and 3 Should items**. The remaining work follows the [release schedule](#release-scope). The selection boxes track intent. Test reports track delivery.

**Current status.** The 1.1.6 candidate includes F16 progress in Dockhaven Files through IFileOperation. F17 and F18 remain planned for 1.1.7. One setup file offers Install or Portable. See the [test report](docs/test-report-1.1.6.md) for the current build, checks and owner tests. The live F03 upgrade and recovery cases, Windows 10, hardware tests and the release decision remain open. [Open decisions and required evidence](#decisions-and-evidence-still-needed)

[Feature selections](#choose-features) · [Release scope](#release-scope) · [Add-on selections](#8-fifty-optional-dock-add-ons) · [Team and delivery](#1-delivery-order) · [PC-first testing and monitoring](#pc-first-testing-and-monitoring) · [Dockhaven folder cleanup](#dockhaven-folder-cleanup) · [Release checks](#9-release-checklist)

## Choose features

For the roadmap, use the saved checkboxes below and in [the 50 add-ons](#8-fifty-optional-dock-add-ons). Mark `- [x]` to include an item or `- [ ]` to defer it. A tick says the item is wanted. [Release scope](#release-scope) says which release ships it.

### Performance and reliability

- [x] **F01** Measure and improve CPU, RAM, startup time and animation performance.
- [x] **F02** Fix resource leaks, crashes and recovery after sleep or Explorer restarts.
- [x] **F03** Allow automatic updates while Dockhaven runs as administrator.
- [x] **F04** Restore desktop right-click and normal input with live wallpapers enabled.
- [x] **F05** Refresh prayer times after reconnecting and prevent duplicate alerts.
- [x] **F06** Fix weather refresh, fallback providers and stale forecasts.
- [x] **F07** Correct per-app CPU and RAM readings.
- [ ] **F08** Show foreground usage time and process uptime.

### Dock and Windows controls

- [x] **F09** Redesign About inside Settings.
- [x] **F10** Fix the All Apps icon in both dock modes.
- [x] **F11** Show only installed apps and remove duplicate or broken entries.
- [x] **F12** Expand All Apps right-click commands and keyboard access.
- [x] **F13** Fix clock spacing and prevent icons from shifting.
- [x] **F14** Add six clock styles with live previews.
- [x] **F15** Show a top-right glass toast for new USB devices.
- [x] **F16** Show animated copy and move progress in Dockhaven Files.
- [x] **F17** Show transfer progress and active task count on the dock.
- [x] **F18** Show active file transfers in Dockhaven Alt+Tab.

### Appearance and wallpaper

- [x] **F19** Apply glass styling across Dockhaven with accessible fallback modes.
- [x] **F20** Redesign the dock cat and add coat choices.
- [x] **F21** Add cat animations, reactions and reduced-motion options.
- [x] **F22** Add the MotionBGS library, local import, previews and favorites.
- [x] **F23** Choose and remember wallpaper resolution per display.
- [x] **F24** Add wallpaper playlists, rotation and multi-display layout controls.
- [x] **F25** Refresh the MotionBGS catalog automatically when a supported feed is available.
- [x] **F26** Add a searchable dock add-on catalog with per-tile switches.

### Harbor D and documentation

- [x] **F27** Review the README on GitHub in light and dark themes at desktop and mobile widths.
- [x] **F28** Prepare editable Harbor D vector artwork and small-size variants.
- [x] **F29** Export the Windows ICO, PNGs and a distinct Recovery icon. Dockhaven 1.1.5 has no tray icon of its own.
- [x] **F30** Apply Harbor D across the app, Windows integration, installer, portable package and public materials.
- [x] **F31** Audit branding, accessibility, display scaling, upgrades and shortcuts.
- [ ] **F32** Add an illustrated MotionBGS import walkthrough after the feature ships.

[Choose individual dock add-ons](#8-fifty-optional-dock-add-ons) · [Read the implementation details](#1-delivery-order)

## Release scope

Your ticks stay as they are. This section only decides which release ships each ticked item, so one slow area cannot hold back the reliability fixes. **Must** items block release approval. **Should** items ship if their gate passes and otherwise move to the next release without a new decision.

### Release 1.1.6 · Reliability and daily use

| Tier | Items | What 1.1.6 contains |
|---|---|---|
| Must | F01, F02 | Baseline measurements on 1.1.5, then fixes for confirmed leaks, crashes and sleep or Explorer-restart failures only |
| Must | F03 | Automatic updates while running as administrator, as decided in [section 3](#automatic-updates-when-running-as-administrator) |
| Must | F04 | Desktop right-click with live wallpaper. Time-boxed investigation; the fallback is a “Pause live wallpaper” dock-menu command (section 3) |
| Must | F05, F06, F07 | Prayer refresh, weather and CPU/RAM readings. F06 is fixed only if the symptom is reproduced, otherwise closed with a note |
| Must | F09, F10, F11, F13, F15 | About, All Apps icon, installed-app list, clock spacing and USB toast |
| Must | F16 | Copy and move progress inside Dockhaven Files only |
| Must | F27, F28, F29, F30 | README review, the icon artwork and exports, and the Harbor D icon swap: executable, installer, shortcuts and a distinct Recovery icon. Dockhaven 1.1.5 has no tray icon of its own, so none is changed |
| Should | F12 | Three added commands in the existing All Apps menu (Copy path, Properties, Uninstall) and keyboard access (Shift+F10 and the Menu key) to that menu. Touch long-press, New window, Hide, Manage hidden apps and the dock-icon menu move to 1.1.7 |
| Should | F14 | Two clock styles, **Compact** and **Stacked date**, chosen from a list that shows an example of each |
| Should | F31 | An audit of the Windows integration and Distribution rows in section 7 |

### Later releases (proposed)

| Release | Items | Reason for the move |
|---|---|---|
| 1.1.7 | F19, F20, F21, rest of F14, rest of F12 | Glass, cat, the other four clock styles, and the rest of the All Apps menu work (touch long-press, New window, Hide, Manage hidden apps, dock-icon menu). Larger visual surface, so they follow the reliability release |
| 1.1.7 | F17, F18 | Dock and Alt+Tab transfer views. Start only if the F16 `IFileOperation` spike passes |
| 1.1.8 | F22, F24 and the file-per-display part of F23 | Wallpaper library: local import, one file per display, playlists. The resolution part of F23 waits with F25. See [the wallpaper library](#motionbgs-live-wallpaper-library) |
| 1.1.8, if approved | F25, the resolution part of F23 and the in-app resolution picker | Start only after MotionBGS confirms a supported feed and media use in writing |
| 1.1.9 onward | F26 and all 31 selected add-ons | The add-on catalog ships with the first batch of add-ons it lists. Themed batches, each starting from the existing code listed in [section 8](#8-fifty-optional-dock-add-ons) |
| Deferred | F08, F32 | Not selected for any current release |

Short names used below: F20 cat redesign, F21 cat animations and reduced motion, F22 MotionBGS library with import and previews, F23 resolution per display, F24 playlists and multi-display layout, F25 automatic catalog refresh, F26 searchable add-on catalog with per-tile switches. A01–A50 are the optional add-ons in section 8.

Close F04 only after the input fix passes. A tested Pause command satisfies the 1.1.6 fallback and leaves the underlying defect open. Record a blocked Must item for Abbas’s scope decision before release. Continue independent work in the meantime.

### Decisions and evidence still needed

| When | Owner | Evidence to record |
|---|---|---|
| Before phase A changes | Integration and QA | Confirm the source baseline at `9773b89`, inventory local edits, back up the test profile and record the installed 1.1.5 measurements. Use a separate candidate folder. |
| During phase A | Reliability and updates | Test the [first upgrade and subsequent unattended upgrade](#acceptance-tests-for-f03) separately. Record the shell user, elevation, final version and number of running copies. |
| During phase B | Windows and interface | Check headset detection and toast placement on real hardware. Record missing hardware as Blocked. |
| Start of phase C | Files and switching | Record the [file-operation experiment](#5-copy-and-move-progress-across-dockhaven), including cancellation, partial results, conflict handling and undo. Select one implementation path. |
| Before publication | Integration and QA, Opus and Astra, Abbas | Review the 1.1.6 evidence, explicitly record deferred Should items, obtain the release decision and retain the rollback package. Cleanup requires separate approval of its exact inventory. |

## Project decisions

- **Owner.** Abbas approves scope decisions and the release. The advisor and reviewer models in [section 1](#1-delivery-order) report to the owner.
- **Phase A priority** — [Automatic updates when running as administrator](#automatic-updates-when-running-as-administrator). After migration to a build with F03, an eligible installed copy can update automatically from an elevated session. The helper and restart run as the original user at standard integrity. All-users setup itself requires administrator permission and starts only after manual consent.
- **Harbor D applies throughout Dockhaven.** Use one design across the Windows app, installer, portable edition, Recovery, documentation and release materials, with one deliberate difference: Recovery keeps a distinct variant (F29). Release 1.1.6 ships the icon swap. The full visual refresh follows in 1.1.7. [See the rollout checklist](#7-harbor-d-across-dockhaven).
- **Wallpaper resolution is the user’s choice once an approved catalog exists.** Until then, MotionBGS videos are imported by hand and Dockhaven reads each file’s real dimensions. [Review the wallpaper flow](#motionbgs-live-wallpaper-library).
- **Add-ons are chosen individually.** [Browse all 50 dock add-ons](#8-fifty-optional-dock-add-ons).

## 1. Delivery order

### Team for implementation

| Role | Model | Reasoning effort |
|---|---|---|
| Advisor | Claude Opus 5.5 (`claude-opus-5-5`) | Medium |
| Advisor | GPT-6.3 Astra (`gpt-6.3-astra`) | Medium |
| Implementation subagent | Claude Sonnet 5.5 (`claude-sonnet-5-5`) | Medium |
| Implementation subagent | Claude Haiku 5.5 (`claude-haiku-5-5`) | Medium |
| Implementation subagent | GPT-6.2 Sol (`gpt-6.2-sol`) | Medium |

Opus and Astra review the scope, shared design decisions and integrated candidate. Their written release recommendation goes to the owner for the release decision.

Sonnet, Haiku and Sol subagents implement the changes, reproduce defects, write targeted regression checks and retest fixes. Assign independent work by area. Give each shared file one subagent owner at a time (a file that appears in several rows of the file boundary below is handed over at each phase gate, in phase order: `App.xaml.cs` belongs to Reliability and updates in phase A and to Windows and interface in phase B, `App.Updates.cs` passes from Reliability in A to Files and switching in C for the transfer guard, and `SettingsWindow.xaml` stays with Windows and interface for B and D1; the string files and `Assets/Lang/*.json` belong to Integration and QA, which merges each phase’s keys at the gate) and run interactive desktop tests one at a time on the designated test PC, which is Abbas’s Windows 11 PC.

| Subagent assignment | Responsibility |
|---|---|
| Reliability and updates | Performance, resource leaks, administrator-mode updates, weather, prayer times and CPU/RAM readings |
| Windows and interface | Both docks, About, All Apps, clock, USB notifications, desktop input and Harbor D controls |
| Files and switching | File operations, transfer state, dock indicators and Alt+Tab |
| Visuals and wallpaper | Glass rendering, cat motion, MotionBGS, resolution selection, branding assets and packaging |
| Add-ons | Implement the checked A-series entries in small groups. Reuse shared services and verify each tile when enabled and disabled. |
| Integration and QA | Build the combined candidate, test all existing and selected features, coordinate fixes, verify cleanup and compare the candidate with 1.1.5. |

### Review every feature and fix defects

1. Inventory the installed and portable editions from the app, Settings, widget catalogs, shortcuts, README and automated checks. Include existing behaviors outside the selection list, such as startup, auto-hide, taskbar recovery, pinning, media, notifications, settings migration and accessibility. Unchecked new features stay deferred.
2. For each feature, record the build, steps, expected result, actual result and **Pass**, **Fail** or **Blocked**. Exercise normal use, disabled states, invalid input and recovery after interruptions where applicable. Use temporary test data for file operations.
3. For every failure, record reproduction steps, severity and the affected feature. Prioritize data loss, crashes, broken input, failed updates and settings loss. Fix the underlying cause, add a regression check where needed and repeat the failing scenario plus related workflows.
4. Review the integrated candidate again. Keep unresolved defects and unavailable hardware or provider tests visible in the review report. A blocked test stays open in the test report. If it blocks a Must item, the owner decides (see [Release scope](#release-scope)).

### Implementation phases

Phases A to D1 are built, gated and tested in sequence, and then ship together as 1.1.6. Each phase ends with a tree that compiles and passes `dotnet test Tests/Dockhaven.Tests.csproj` and the in-app checks. Group later phases by the release numbers in [Release scope](#release-scope).

| Phase | Release | Deliverable | Gate for moving on |
|---|---|---|---|
| A · Reliability | 1.1.6 | Elevated-session updates, baseline measurements, desktop right-click, prayer and weather recovery, accurate system readings | A fixed build updates from an elevated session and restarts once as the same standard user. With reachable providers, prayer times and any reproduced F06 refresh fix recover within 60 seconds after reconnect or resume. Record provider throttling separately. With wallpaper on, desktop right-click works, or the “Pause live wallpaper” dock-menu command is shipped and F04 stays open. No duplicate prayer alerts. |
| B · Daily use | 1.1.6 | About, All Apps, clock (two styles), USB toast | Keyboard, Arabic RTL, light, dark and high-contrast checks pass in both docks. |
| C · File transfers | 1.1.6 (Files only) · 1.1.7 (dock and Alt+Tab) | One transfer model shown in Dockhaven Files first | Copy, move, cancellation, conflicts and interrupted drives pass data-integrity tests. |
| D · Visual refresh | D1 icon swap 1.1.6 · D2 glass and cat 1.1.7 · D3 wallpaper library 1.1.8 | D1: Harbor D icons on the executable, installer, shortcuts and Recovery. D2 and D3 as in [Release scope](#release-scope) | D1: branding verified after clean install and upgrade. D2: the contrast and reduced-motion checks in section 6 pass, written into the 1.1.7 specification. D3: wallpaper choices survive restart. |
| E · Add-ons | 1.1.9 onward | Selected add-ons in small batches | Compare each batch with the baseline. Disabled tiles do no background work. |

Define the shared Harbor D colors as named brushes in 1.1.7. In 1.1.6 Harbor D replaces the existing icon files and the code and documents that use them (the D1 row below); named brushes are not introduced. Apply the Must and Should rules in [Release scope](#release-scope) to any provider dependency.

### File boundary for 1.1.6

These tables fix what each phase may change. Anything outside them needs a plan edit first. Paths are relative to the repository root and were checked to exist in the 1.1.5 tree unless marked **Create**.

**Strings.** Every new `UiText` key needs the Turkish and English pair in `Services/UiText.cs` (Turkish first, then English), the Arabic text in `Services/UiText.Arabic.cs`, and the English text in `tools/en_keys.json`. `tools/check_lang.py` then requires the key in every `Assets/Lang/*.json` file, with matching placeholders, so each phase that adds strings edits all of them. Produce the other languages with `tools/translate.py` (read its usage text first). If it cannot run, copy the English text into each file so `check_lang.py` passes, and list those keys as untranslated in the test report. F03 messages use the inline `T(english, arabic)` form already used in `App.Updates.cs`.

**Test report.** `docs/test-report-1.1.6.md` (Create) holds one table row per inventory item with the build, steps, expected result, actual result and **Pass**, **Fail** or **Blocked**, and the untranslated-key list.

**Plan amendments.** A confirmed F01 or F02 defect, or a failure found in the feature review, may need a file outside the tables. For any such change, record the file, defect and owner approval under [Plan amendments](#plan-amendments) before the file is touched.

| Phase | Area | Modify | Create |
|---|---|---|---|
| A | F03 updates | `App.Updates.cs`, `App.xaml.cs`, `Checks.Updater.cs` (including the test-only update fixture) | `Services/DeElevatedLauncher.cs`, `Tests/UpdateElevationTests.cs` |
| A | F04 desktop input | `Services/LiveWallpaper.cs`, `DockWindow.Actions.cs` (compact dock menu), `MainWindow.DockMenu.cs` (full dock menu, built at line 66); `MainWindow.DockGlass.cs` only if the investigation finds the cause there, `Checks.Extras.cs` for the pause and resume regression check | none |
| A | F05 prayer | `Widgets/PrayerWidget.cs`, `Services/PrayerReminder.cs`, `Tests/PrayerTimesTests.cs` | `Services/PrayerSchedule.cs` |
| A | F06 weather | `Services/Widgets/WeatherService.cs`, `Widgets/WeatherWidget.cs`, `DesktopWidgets/Kinds/WeatherWidgets.cs`, `Checks.Weather.cs` | none |
| A | F07 readings | `Widgets/SystemWidget.cs`, `Services/Widgets/CpuTop.cs`, `DesktopWidgets/Kinds/SystemWidgets.cs`, `Services/Promo.cs` (DEBUG only; keeps compiling) | `Tests/CpuTopTests.cs` |
| A | Baseline | none | `tools/sample-resources.ps1`, `docs/baseline/*.csv` (its output) |
| B | F09 About | `SettingsWindow.xaml`, `SettingsWindow.DockFeatures.cs` (`About_Click`), `Checks.Features.cs` (line 86 reads `AboutButton`; lines 59–61 check the tab order); reads state from `App.Updates.cs` | none |
| B | F10–F12 All Apps | `DockWindow.cs`, `MainWindow.xaml` (comment only), `Services/AppCatalog.cs`, `AppGrid.cs` | `Services/AllAppsGlyph.cs`, `Services/ShellProperties.cs`, `Tests/AppCatalogFilterTests.cs` |
| B | F13–F14 clock | `Widgets/ClockWidget.cs`, `Services/TimeFormat.cs`, `Preferences.cs`, `SettingsWindow.xaml`, `SettingsWindow.DockFeatures.cs`, `AppOptionsPanel.cs` | `Services/ClockLayout.cs`, `Tests/ClockLayoutTests.cs` |
| B | F15 USB toast | `App.xaml.cs` (start next to `UsbStorage.StartWatching`, line 175; stop next to `UsbStorage.StopWatching` in `OnExit`, line 371) | `Services/UsbDeviceWatcher.cs`, `UsbToast.cs`, `Tests/UsbDeviceClassifierTests.cs` |
| C | F16 Files progress | `Files/FileOperations.cs`, `Files/FilesWindow.Operations.cs`, `Files/FilesWindow.cs`, `App.Updates.cs` (active transfer guard) | `Files/TransferProgress.cs`, `Tests/TransferProgressTests.cs`; `Files/FileOperationInterop.cs` only if the spike passes |
| D1 | F27–F31 icon swap | `Assets/Dockhaven.ico`, `Assets/Dockhaven.svg`, `Assets/Icons/app.png`, `docs/images/logo.svg`, `docs/images/logo.png`, `Dockhaven.csproj` (line 38, the Recovery `/win32icon:` switch), `installer/Dockhaven.iss` (the Recovery shortcut at line 53 gets `IconFilename`), `SettingsWindow.xaml`, `AboutWindow.cs` (only if it names the old icon files), `Widgets/PhoneLink.cs`, `README.md`, `docs/images/harbor-d.png` (commit as it is) | `Assets/DockhavenRecovery.ico`, `docs/images/logo-d.svg`, `docs/images/logo-mono.svg`, `docs/images/logo-recovery.svg`, `docs/images/icons/harbor-d-<size>.png` and `docs/images/icons-recovery/harbor-d-<size>.png` for 16, 24, 32, 48, 64, 128, 256, 512 and 1024 px, `tools/make_ico.py` |
| Release | Version and packages | `Dockhaven.csproj` (`<Version>`), `installer/Dockhaven.iss` (`AppVersion` and header comment), `README.md` (download links in a separate post-publication commit) | `docs/test-report-1.1.6.md` |
| Every phase | Strings | `Services/UiText.cs`, `Services/UiText.Arabic.cs`, `tools/en_keys.json`, the `Assets/Lang/*.json` files | none |

`Assets/Icons/*.png` is compiled into the assembly (`Dockhaven.csproj` line 29), so the exported PNG set lives under `docs/images/icons/`, not under `Assets/Icons/`. `Recovery/Recovery.cs` has no icon code and is not changed. `MainWindow.Shortcuts.cs` keeps its own `SHFileOperation` call and declaration in 1.1.6; folding it into the new transfer path is a 1.1.7 task. Source files are never deleted in 1.1.6; deletion is limited to the [cleanup list](#dockhaven-folder-cleanup). File lists for 1.1.7 and later are written before each of those releases starts.

### Plan amendments

Each entry: date, file, defect or reason, approved by the owner.

- **2026-12-14 · Scope pulled into 1.1.6 · approved by Abbas (chat request "add or fix to 1.1.6 locally").** F19 glass quality, F20 cat refinement and coats, F21 cat behaviours and activity levels, F22 local wallpaper library, F23 file-per-display, F24 playlists and multi-display layout, F32 wallpaper walkthrough, all of F12, all six F14 clock styles, and the F16 `IFileOperation` path. Files touched beyond the 1.1.6 boundary table: `MainWindow.DockGlass.cs`, `ThemeManager.cs`, `DockSettings.cs`, `Design/Theme.xaml`, `Services/DockCat.cs`, `Services/DockEffects.cs`, `Services/LiveWallpaper.cs`, `SettingsWindow.xaml`, `AppGrid.cs`, `Services/AppCatalog.cs` and new library, glass and clock files. New setting keys `GlassQuality`, `CatCoat`, `CatActivity` and `TransferEngine` are provisional until the owner approves the names.
- **2026-12-14 · F25 and the resolution picker stay out of 1.1.6.** MotionBGS has not confirmed a feed or media use in writing. Local library only; Browse MotionBGS opens the website.
- **2026-12-14 · Single setup file · approved by Abbas.** One `Dockhaven-Setup-<version>.exe` with Install or Portable chosen on its first page. The Portable ZIP is no longer built or uploaded; the release checklist's two-asset step is retired.
- **2026-12-14 · Windows 10 (2004, build 19041) and later accepted by the installer; labelled "under testing" in every README. Per-user install without UAC by default, all-users install on request. Approved by Abbas.**
- **2026-12-14 · Harbor D installer artwork (welcome panel, header logo, edition banner) · approved by Abbas.**

### New strings for 1.1.6

Each key goes into `UiText.cs` (Turkish, English), `UiText.Arabic.cs` and `tools/en_keys.json`. English text is given here. The implementer writes the Turkish and the Arabic, and the owner checks the Arabic. Turkish is built in and has no `Assets/Lang/tr.json`, so `tools/translate.py` cannot produce it. The other languages come from `tools/translate.py`, which calls a web service, so run it with network access: `python tools/translate.py --missing tools/en_keys.json <codes>`, where `<codes>` is every file name in `Assets/Lang` without `.json`.

| Feature | Keys and English text |
|---|---|
| F04 | `LiveWallpaperPause` “Pause live wallpaper”, `LiveWallpaperResume` “Resume live wallpaper” |
| F05 | `PrayerUpdated` “Updated {0}” |
| F06 | `WeatherUpdated` “Updated {0}” |
| F07 | `SysTopApps` “Top apps”, `SysMeasuring` “Measuring…”, `SysUpdated` “Updated {0}” |
| F09 | `AboutInstalled` “Installed”, `AboutPortable` “Portable”, `AboutCopyVersion` “Copy version”, `AboutCheckNow` “Check for updates”, `AboutChecking` “Checking…”, `AboutLastCheck` “Last checked {0}”, `AboutUpdateAvailable` “Version {0} is available”, `AboutUpToDate` “Dockhaven is up to date”, `AboutGetSetup` “Get the latest setup (choose Portable)”, `AboutReleaseNotes` “Release notes”, `AboutGitHub` “GitHub”, `AboutLicense` “License”, `AboutNotices` “Third-party notices”, `AboutPrivacy` “Privacy”, `AboutReport` “Report a problem” |
| F12 | `AppGridCopyPath` “Copy path”, `AppGridProperties` “Properties”, `AppGridUninstall` “Uninstall”, `AppGridUninstallConfirm` “Open Windows Settings to uninstall {0}?” |
| F14 | `ClockStyleLabel` “Clock style”, `ClockStyleStacked` “Stacked date”, `ClockStyleCompact` “Compact” |
| F15 | `UsbToastStorage` “USB drive”, `UsbToastPhone` “Phone or media device”, `UsbToastAudio` “Headset or audio device”, `UsbToastPreparing` “Preparing…”, `UsbToastOpen` “Open”, `UsbToastEject` “Safely eject”, `UsbToastDismiss` “Dismiss”, `UsbToastSettings` “Device settings”, `UsbToastBusy` “The device is busy. Close any open files and try again.”, `UsbToastFree` “{0} free” |
| F16 | `FilesTransferWorking` “Working…”, `FilesTransferTitle` “Transfers”, `FilesTransferPreparing` “Preparing…”, `FilesTransferDone` “Done”, `FilesTransferCanceled` “Canceled”, `FilesTransferPartial` “Partly completed”, `FilesTransferFailed` “Failed”, `FilesTransferItems` “{0} items” |

### Decisions to confirm during implementation

- Issue #10 concerns WinGet. No issue or PR for a weather defect has been identified, so F06 starts with a reproduction. If none is found, close F06 with a note. [Issue #10](https://github.com/tigrisloop/dockhaven/issues/10) · [PR #18](https://github.com/tigrisloop/dockhaven/pull/18)
- F07 covers accurate per-app CPU and RAM. F08 foreground usage and uptime stay deferred, so do not build the Active today and Uptime columns. A09 is a separate, manually controlled project timer.
- Cover copy and move operations initiated in Dockhaven Files first. The Alt+Tab changes apply to Dockhaven’s own switcher. Treat unrelated Windows Explorer transfers as a separate feasibility study.
- Cover USB storage and other newly connected USB devices. Offer file actions only for accessible volumes.

## 2. Performance and stability

### PC-first testing and monitoring

1. **Before changes**, confirm the candidate source descends from `9773b89` or the agreed successor and record the running 1.1.5 version, PC hardware, active display resolution, refresh rate, scaling and power mode. Back up preferences, pins, layout and startup state. Keep the working installer and Recovery tool available.
2. **Test locally first.** Build the candidate in a separate folder on Abbas’s Windows 11 PC and use an isolated profile for smoke tests. Exercise the active monitor at its actual resolution and refresh rate, including edge placement, text clipping, animations and right-click. Confirm connected displays at test time. Test a second physical screen when available and label simulated checks separately.
3. **Monitor the same workloads on both builds.** Capture CPU, RAM, GPU load, frame times, input latency, handles, errors and crashes at idle, under load and after closing each feature. Repeat with glass, live wallpaper, cat animations, transfers and Alt+Tab active together. Record before/after measurements and the exact settings used.
4. **Retest after fixes and cleanup.** Run targeted regression checks per fix and the combined desktop suite at each phase gate. Reserve the eight-hour run for the integrated release candidate. After any approved cleanup, rebuild and compare the package contents, then rerun the desktop, upgrade and recovery checks. Repeat the long run if the rebuilt candidate changes runtime behavior. Verify that settings, startup and the Windows taskbar recover correctly.
5. **Report before publishing.** Summarize feature coverage, defects found and fixed, retest results, performance changes, cleaned folders, remaining blockers and the rollback path. Present the evidence for release review before tagging 1.1.6.

**Measure first.** Use a fixed set of apps, theme, widgets and display settings on 1.1.5 and on each candidate build. `Services/ResourceSample.cs` is a 60-second in-app self-measurement and does not cover child processes or long runs, so phase A creates a separate script, `tools/sample-resources.ps1 -Seconds <n> -Scenario <name> -OutFile docs/baseline/<build>-<scenario>.csv`. It writes a CSV with the columns `timestamp,process,pid,cpu_ms,working_set,private_bytes,handles,gpu_pct`, one row every five seconds, of CPU time, working set, private bytes and handle count for the `Dockhaven` process and for each `msedgewebview2` process in that Dockhaven instance’s process tree, including grandchildren, plus GPU utilization from the `\GPU Engine(*)\Utilization Percentage` counter filtered to those process IDs. Frame times and click response come from PresentMon and the screen recording and are entered in the test report by hand. Match processes by PID and creation time to avoid counting reused IDs. Report CPU as 100 × the change in CPU milliseconds divided by elapsed milliseconds for the same interval, summed over the tracked tree. Break out GPU video decode when wallpaper is active. Record unavailable counters as missing measurements.

| Scenario | Acceptance target (proposed until the 1.1.5 baseline is recorded; then binding) |
|---|---|
| Idle desktop, effects off | After a two-minute warm-up, average at most 1% of one logical CPU core over ten minutes. Record working set, private bytes and handle count from the CSV. |
| Repeated use | Open and dismiss Start, All Apps, Settings and Alt+Tab 100 times. After settling, private bytes stay within 10% of the warmed baseline and handle counts stop growing. |
| Responsiveness | Record 30 warm opens per surface for Start and Alt+Tab. At least 29 of 30 must show the first usable control within 150 ms. Record input-to-first-paint time from a screen capture and confirm the first keyboard action takes effect. Count ignored input as a failed trial. Report cold opens separately. |
| Animation | At 60 Hz, at most 5% of frames over 16.7 ms while moving the pointer across icons. Measure with the cat, glass and wallpaper active together once those ship (1.1.7); in 1.1.6 measure the existing effects. Measure frame time with PresentMon (`PresentMon.exe -process_name Dockhaven.exe`). |
| Cat idle (1.1.7) | With the cat on and the dock idle, average at most 1% of one logical CPU core over ten minutes. |
| Long sessions | Run an eight-hour soak with lock, sleep, network loss, Explorer restart and monitor removal. Require zero crashes, stuck overlays, duplicate alerts or lost settings. |

**Fix only what the baseline shows, in order of measured impact.** Each item is a hypothesis; implement it only when the baseline CSV shows the cost it removes. A defect counts as confirmed when it reproduces twice in the test report; a miss against a proposed target counts only after the owner accepts the targets from the recorded baseline.

- Stop animation ticks and screen captures when surfaces are hidden. Reuse the last frame until a replacement is ready. Cancel obsolete work on close, monitor changes and rapid searches.
- Share CPU, RAM, weather and prayer snapshots between visible consumers. Avoid separate polling loops per monitor. Load process details only while their panel is visible.
- Decode thumbnails away from the UI thread. Limit concurrent image work and bound video, thumbnail and icon caches. Evict unused entries before active items. Set the limits from the measured baseline and write them into the test report.
- Audit subscription cleanup, graphics handles and WebView2 lifetimes. Test repeated enable and disable cycles, including rendering failure and Explorer restart.

**Recovery and diagnostics.** Revert an unusable theme or video to the last working configuration. Diagnostic drafts on GitHub stay opt-in and reviewable and omit file paths, window titles and private data by default.

**Test matrix.** Compact and full docks, every edge, English and Arabic, 12/24-hour clocks, light and dark, high contrast, reduced motion, 100–200% scaling, mixed-DPI monitors, laptop battery and integrated graphics. Record real hardware separately from simulated placements.

## 3. Reliability fixes

### Automatic updates when running as administrator

**Goal.** After upgrading to a build containing F03, a user who starts an installed copy with **Run as administrator** and enables **Install updates automatically** receives the next stable release without reopening Dockhaven first.

**What 1.1.5 does.**

- `CheckForUpdatesAsync` in `App.Updates.cs` returns early when the process is in the Administrator role (lines 70–75). The dock menu, App options and About all call it, so all of them are blocked.
- Download, URL, size and SHA-256 checks, and staging, already work in `Services/ReleaseUpdate.cs`.
- The check runs 20 seconds after startup and then every six hours. When automatic installation is on and a full-screen app is in front, the background check returns at `App.Updates.cs:95` and tries again at the next six-hour tick.
- After the download, `ExitDock()` closes the app. `OnExit` (`App.xaml.cs:380–382`) calls `StartUpdateInstaller` (`App.Updates.cs:130`), which starts the installer with `UseShellExecute` and the arguments `/SP-`, `/SILENT`, `/NORESTART`, `/DOCKHAVENUPDATE=1` and `/DIR=<current folder>`. From an elevated Dockhaven the installer would also be elevated.
- The installer uses `PrivilegesRequired=lowest` and `CloseApplications=yes`. Its `[Run]` entry `--restart` (flags `skipifnotsilent`, check `IsDockhavenUpdate`) reopens Dockhaven after a silent update. A restart that arrives while the old process is still ending is absorbed by the `--restart` mutex retry in `App.xaml.cs:130` (up to 30 tries, 100 ms apart).
- If the installer cannot start, `StartUpdateInstaller` shows “The update installer could not start. Dockhaven will reopen.” and `OnExit` restarts Dockhaven (`App.xaml.cs:382–386`).

**Implementation.**

1. Dockhaven checks the install registration and update feed. Standard and elevated launches both use an observer copy of Dockhaven under the original Windows account at standard integrity. For an elevated launch, verify that the linked token and desktop shell have the same SID, session and logon. Stop when the session or install scope cannot be verified.
2. The helper finds the release. Dockhaven applies update notification and consent preferences. Automatic installation is available for per-user installs, with deferral for full-screen apps and file transfers. All-users installs require a manual update check before setup can ask for administrator permission. A pipe carries the offer and consent, and each side verifies which process is connected.
3. The helper downloads and verifies setup, then starts it before Dockhaven closes so Windows can ask for administrator permission if needed. Setup signals that it is ready and waits for permission to write. The helper allows setup to continue after Dockhaven commits shutdown, exits and the original shell is still present.
4. Record the target version, UTC creation time and elevation state in the restart marker. Setup restarts Dockhaven under the original account. The new app cleans up staged update files and shows one notice when the previous app ran elevated. After a failed setup that followed shutdown, the helper records the failed version before reopening Dockhaven. The same or an older offer needs a manual retry. A newer offer can update automatically when eligible.

### Acceptance tests for F03

- **Unit** — `Tests/UpdateElevationTests.cs` covers `Decide` (all four results), `BuildCommandLine` (spaces, quotes, `/DIR=`) and marker matching, expiry, invalid data, a failed setup followed by an ordinary restart, and duplicate consumption. The xUnit project cannot reuse `UpdateFixture`, which is a private class in `Checks.Updater.cs:80`, so the test file defines its own small `HttpMessageHandler` for `ReleaseUpdate.CheckAsync(HttpClient, …)`.
- **In-app check** — extend `CheckReleaseUpdater` in `Checks.Updater.cs` (`--check-updater`) with the elevated cases and a no-duplicate-installer case. It must keep printing `PASS release updater`, which `.github/workflows/release.yml:67` requires.
- **First migration.** Use a separate Windows test account on the designated PC. Install the published 1.1.5 package. Confirm the elevated check exits early, then use a normal launch or run the verified 1.1.6 candidate installer manually. Check preserved settings, pins, startup choice and Recovery. This verifies migration only.
- **Unattended upgrade.** Create two local QA builds containing F03, with strictly increasing test versions. Use the first as the installed source and the second as the installer payload. Compile only the test builds with `DOCKHAVEN_UPDATE_TEST`. Place a two-line file named `Dockhaven.UpdateTest.txt` beside the installed test executable with the target version and the absolute installer path. Supply a local `HttpMessageHandler` through the existing `ReleaseUpdate.CheckAsync(HttpClient, …)` and `DownloadAsync(HttpClient, …)` overloads. Extend the fixture in `Checks.Updater.cs` to serve release metadata and the real local installer bytes at the expected request URLs. Retain version, size, URL and SHA-256 checks. Exercise the normal startup timer, installer and restart. Exclude the test override from release builds and verify production metadata separately. This avoids an authentication dependency on a private GitHub repository. [GitHub latest-release access](https://docs.github.com/en/rest/releases/releases#get-the-latest-release)
- **Pass criteria.** Start the first QA build elevated with automatic installation enabled. Require exactly one setup launch and one running copy of the newer build, both under the original user with standard permissions. Check one notice in each dock mode on separate runs. Repeat with automatic installation off, notifications off, overlapping requests, a changed shell session and full-screen deferral. Repeat with an active transfer once phase C is integrated. Simulate offline startup, corrupt bytes, canceled shutdown, setup launch failure and installation failure. Verify recovery, stable settings and no restart loop. Log fixture results separately from a read-only production feed check. Never publish the test builds.

Files: see [File boundary for 1.1.6](#file-boundary-for-116).

### Desktop right-click with live wallpaper

`Services/LiveWallpaper.cs` creates a layered, click-through window (`WS_EX_TRANSPARENT`) and places it directly above `Progman`. Desktop icons are hidden while it plays by design (the `LiveWallpaperHelp` text says so), and a two-second update re-attaches the window. The cause of the lost right-click is not known. This is a time-boxed investigation of at most two working days. If the cause is not found, ship the fallback below and keep F04 open.

- Test empty desktop, desktop icons, Dockhaven icons and the taskbar separately. Record which window receives right-click, mouse-up and keyboard context-menu events. Repeat after Win+D, resolution changes, Explorer restart and screen unlock.
- Keep the video window click-through and attached above `Progman`, as now. Check that it reattaches when the desktop is recreated. Do not intercept or replay global mouse clicks.
- **Fallback (shipped if the cause is not found).** Add **Pause live wallpaper** (and **Resume live wallpaper** while paused) to both dock menus: `BuildMenu` in `DockWindow.Actions.cs` (compact dock) and the menu built at `MainWindow.DockMenu.cs:66` (full dock). Show the item only while the live wallpaper setting is on. Add `LiveWallpaper.UserPaused` (a runtime-only `bool`) and `LiveWallpaper.SetUserPaused(bool paused, string? path)`: pausing sets the flag and calls `Stop()`; resuming clears it and calls `Apply(true, path)`. `Apply` starts with `if (UserPaused) { Stop(); return; }`, so the existing callers in `MainWindow.xaml.cs` (lines 103 and 1861) need no change. The menus pass `FeaturePreferences.Current.LiveWallpaperPath` (reachable as `_app.FeaturePreferences.Current` from `DockWindow`, as in `PrayerReminder`). The flag is not saved, so a restart plays the wallpaper again. If the cause is found instead, write the cause and the fix as a [plan amendment](#plan-amendments) before coding; the fix is limited to `Services/LiveWallpaper.cs` and `MainWindow.DockGlass.cs`. Windows shows its own wallpaper and the desktop icons while paused. Confirm desktop selection rectangles, drag-and-drop, double-click, Shift+F10 and right-click on each connected display and on the taskbar.


### Prayer times after reconnect

The prayer widget starts a fetch only when its key (date, city, country, method, Asr setting and location) changes (`Widgets/PrayerWidget.cs:95–102`). If a request fails and the key stays the same, no new fetch starts, so the widget may stay stale after the network returns. `PrayerReminder.LoadAsync` (`Services/PrayerReminder.cs:87`) fetches separately and waits 45 seconds after an offline failure. Reproduce the stale case first, with the network off and then on.

- **One owner.** Create `Services/PrayerSchedule.cs`, a static class:
  - `static string KeyFor(DateTime day, string city, string country, string location)` trims all text and returns `yyyyMMdd|city|country|PrayerTimes.Method|PrayerTimes.Hanafi|location`, which is the widget’s existing key. `PrayerSchedule.LocationKey(Prefs.PrayerLocation)` (`internal static string`, empty for null, otherwise the record’s `ToString()`) makes the `location` argument, so both callers compute the same key.
  - `static Task<Dictionary<string, TimeSpan>> GetAsync(string key, Func<CancellationToken, Task<Dictionary<string, TimeSpan>>> fetch, CancellationToken token)` keeps one in-flight task per key and ignores a late reply for an old key. The shared fetch runs under its own `CancellationTokenSource` with a 20-second timeout per attempt (the reminder’s current value); the caller’s `token` cancels only that caller’s wait. If the key has a valid cache entry, `GetAsync` returns it at once. Otherwise it awaits the first attempt and, if that fails, throws the last exception, so the widget’s `_failed` state and the reminder’s catch block behave as today; the retry loop keeps running in the background and raises `Refreshed` on success. Callers pass their existing `PrayerTimes.FetchAsync(...)` call as `fetch`, so the location and place logic stays where it is.
  - `static event Action<string>? Refreshed`.
  - `PrayerWidget.LoadAsync` and `PrayerReminder.LoadAsync` both call `GetAsync` instead of `PrayerTimes.FetchAsync`, and the reminder’s 45-second back-off is removed. `Prayer.cs:68` is the city check in the prayer settings dialog and is not changed.
- **Retry.** `PrayerSchedule.NextRetryDelay(int attempt)` is `internal static`, pure, and returns 15 seconds, 1 minute, 5 minutes, then 15 minutes for every later attempt. `PrayerSchedule` retries on `NetworkChange.NetworkAvailabilityChanged`, `SystemEvents.PowerModeChanged` (resume), `SystemEvents.TimeChanged` and when the date changes. It groups events that arrive within 2 seconds into one retry, resets the attempt counter to 0 on each such event, and raises `Refreshed(key)` on the UI dispatcher after a successful refresh. The widget and reminder each check the key against the current settings, read the new schedule from cache and update their own state before rendering or checking alerts. Coalesce retries while an attempt or delay is pending. Remove subscriptions and cancel old retries on a key change or when the final consumer exits.
- **Cache.** `prayer-cache.json` under `App.DataDirectory` holds the key, `TimeZoneInfo.Local.Id`, a UTC save timestamp and all the fields `FetchAsync` returns (the five prayers plus Sunrise and Midnight, as `PrayerWidget.cs:21` indexes them). Use it only when the key (which contains today’s date) and the time zone match, and then show `PrayerUpdated` (“Updated HH:mm”, the time it was saved) in the header line of the open prayer card, formatted through the same digit path as the card’s times. Never schedule alerts from a cache dated yesterday.
- **Alerts.** `PrayerReminder.Due` already drops an alert more than two minutes late. Keep it and keep skipped prayers. Add `HashSet<string> _announced` in `PrayerReminder`, keyed `yyyy-MM-dd|Prayer|at` or `before`, checked in `Check()` before `Announce`, so each alert is announced once even if two refreshes run. The check is the pure `internal static bool MarkAnnounced(ISet<string> announced, DateTime day, string prayer, bool atTime)` in `PrayerReminder`, which returns false for a repeat, so `Tests/PrayerTimesTests.cs` can call it.
- **Tests.** `Tests/PrayerTimesTests.cs` covers `NextRetryDelay`, `KeyFor` and the announced-once rule. Manual: offline startup, a failed request at midnight, reconnection around prayer time and repeated network changes. Verify one shared fetch after a reconnect burst, independent waiter cancellation and rejection of late replies after a city change. Expect at most one alert per enabled event, with separate keys for the advance reminder and prayer time. Respect the two-minute cutoff.

### Weather reliability

No weather defect has been reported (see the issue note above), so this item starts with a reproduction and can close without code changes.

- **Reproduce first.** Use the selected city, units, language, time zone, connection state and the actual provider response. Verify the dock tile (`Widgets/WeatherWidget.cs`), the expanded card and the desktop widget (`DesktopWidgets/Kinds/WeatherWidgets.cs`) agree. Write each reproduced defect, its cause and the fix as a [plan amendment](#plan-amendments) before changing code. If nothing reproduces, close F06 with a note in the test report.
- **Starting design for confirmed failures.** `WeatherService` already keeps one in-memory place for the current city and catches only network and timeout failures (`Services/Widgets/WeatherService.cs:31–46`). Keep Open-Meteo primary and MET Norway as backup. Keep coordinates per city for the session (a dictionary from city name to latitude and longitude) so a geocoding outage does not stop the fallback for a known city. Treat malformed data as a failure too. Distinguish unknown city, offline, rate-limited and unavailable states with the existing status text, and add keys only for states that have none. When a provider returns a retry delay, wait that long, with 5 minutes as the default.
- **Stale data.** Refresh after reconnect and resume (the same events as `PrayerSchedule`), cancel stale city requests, and ignore an old response after a new city is selected. Show the last successful update time with `WeatherUpdated` (“Updated {0}”) and keep the city name with a cached report.
- **Tests.** Both providers offline, malformed data, timeout, rate limiting, rapid city changes, Arabic names and locations across midnight, in `Checks.Weather.cs`.

### System panel readings

`Widgets/SystemWidget.cs` `BuildPopup` (lines 209–244) shows CPU, RAM and VRAM cards, an uptime footer and a Task Manager button. 1.1.6 adds one section, **Top apps**, between the cards and the footer. F07’s defects in 1.1.5 are that no per-app RAM is shown anywhere and that `CpuTop` keeps one shared set of previous samples, so each caller measures CPU over the other caller’s interval.

- **Layout.** Five rows of app name, CPU % and RAM (for example “Google Chrome · 12% · 850 MB”). The order is fixed, CPU descending; there is no sort control. A caption shows `SysUpdated`. Rows show a dash and `SysMeasuring` until the second sample.
- **Sampler.** `CpuTop` keeps one shared set of previous samples, so two callers would each measure over the other’s interval (the desktop widget calls it at `DesktopWidgets/Kinds/SystemWidgets.cs:145`). Move the sampling state into a class `CpuSampler` (instance fields `Previous` and `_previousAt`, the same logic and the same 30-second reset). `CpuTop.Sample(count)` keeps its signature, uses a default instance for the desktop widget and keeps the DEBUG `Promo.On` check (`CpuTop.cs:25–27`). `SystemWidget` owns its own `CpuSampler`.
- **Data.** Grouping by `ProcessName` stays. `CpuUser` becomes `record CpuUser(string Name, string? Path, double Percent, long WorkingSetBytes = 0)`, so the three-argument calls in `Services/Promo.cs:40–43` (DEBUG builds) still compile. `CpuSampler` adds a `Dictionary<string, long>` and sums `Process.WorkingSet64` for every process of each group, before the `used <= 0` skip at `CpuTop.cs:47`, so idle processes of the same program count. A changed process start time or decreasing processor counter signals a reused PID. Start a new sample history for that process.
- **When it runs.** The tile’s 2-second timer calls `SystemWidget.Sample()`, which rebuilds the popup on every tick while it is open (line 120). In `Sample()`, when the popup is open, call `_cpuSampler.Sample(5)` once, store the result in a field and let `BuildPopup` read that field. Do not call the sampler from `BuildPopup`.
- **Strings.** `SysTopApps`, `SysMeasuring`, `SysUpdated` (see New strings).
- **Pass condition.** Over the same 30-second interval, each listed app’s CPU is within 3 percentage points and its RAM within 10% of the Details view’s “Working set (memory)” column (add it with Select columns), summed over the same processes. Test a multi-process browser, a restarted process and overnight sleep. `Tests/CpuTopTests.cs` tests `CpuSampler.Share`, an `internal static double Share(double processorMs, double elapsedMs, int logicalProcessors)`, the extracted percentage calculation.
- F08 (foreground time and uptime) is deferred. Do not build those columns or any usage history.

## 4. Everyday interface fixes

### About inside Settings

Replace the single **About** button on the About tab (`AboutButton`, `SettingsWindow.xaml:363–367`, handler `About_Click` in `SettingsWindow.DockFeatures.cs:40`) with an inline panel named `AboutPanel`. `AboutWindow.Show` stays: the dock menu (`MainWindow.DockMenu.cs:231`) and the feature-dock settings page (`Settings.cs:69`) still open it. `Checks.Features.cs` line 86 reads `settings.AboutButton`; replace it with a check that `settings.AboutVersionText.Text` (a `TextBlock` named `AboutVersionText` in the header row of `AboutPanel`) equals `AboutWindow.Version`. Lines 59–61 assert that Tab from `RecentStartToggle` reaches `TimeFormatBox`, so `ClockStyleBox` goes after `TimeFormatBox` in the XAML tab order. Reuse the update state that `App.Updates.cs` exposes (`AvailableUpdate`, `LastUpdateCheck`, `UpdateStateChanged`) and the version from `AboutWindow.Version`; `AppOptionsPanel.cs:138–150` shows the existing usage.

- **Layout** (a vertical `StackPanel` in the existing tab, styles as on the neighboring tabs):
  1. Header row: `Assets/Icons/app.png` at 48 px, “Dockhaven” at 26 px, the version, `AboutInstalled` or `AboutPortable` (from `ReleaseUpdate.IsInstalled()`) and the `AboutCopyVersion` button.
  2. Update row: the `AboutCheckNow` button (calls `CheckForUpdatesAsync`; shows `AboutChecking` and is disabled while it runs), then a status line with `AboutUpToDate`, or `AboutUpdateAvailable` with the version, and `AboutLastCheck`. For a portable copy the status line is followed by an `AboutGetSetup` link to `https://github.com/<repository>/releases/latest`, where `<repository>` is `ReleaseUpdate.Repository`. For an installed copy, an available update uses the existing install prompt.
  3. Links row: `AboutReleaseNotes` (`/releases`), `AboutGitHub` (the repository page), `AboutLicense` (`/blob/main/LICENSE`), `AboutNotices` (`/blob/main/THIRD_PARTY_NOTICES.md`), `AboutPrivacy` (`/blob/main/README.md#privacy-and-security`) and `AboutReport`, which calls `DiagnosticReport.Show(app, owner)` (`AboutWindow.cs:74`) so the user reviews the report before sending. All editions use these web links for the license and notices.
- The panel text must read correctly in English and in Arabic (right to left). Test offline, current, update available, download failure, both editions and keyboard navigation. Do not show a “signed build” status.

### All Apps icon, installed inventory and right-click

**F10 icon.** The full dock shows nine colored rounded squares on a gray gradient tile (`MainWindow.xaml`, the button `AppGridButton`). The compact dock uses the font glyph `\uE71D` through `ActionButton` (`DockWindow.cs:240`, `ActionButton` at lines 281–289), which only accepts a glyph string. Create `Services/AllAppsGlyph.cs` with `internal static FrameworkElement Create()`, which returns a `Viewbox` holding a 24×24 canvas with the same nine squares and the same colors (5.5 px squares with a 1.6 px radius at 2, 9.25 and 16.5 px). Add the colors once as `AllAppsGlyph.Colors`, and put a comment in `MainWindow.xaml` (a file in the F10–F12 boundary row) pointing to it. Build the compact button with the content override used by the pin buttons (`DockWindow.cs:251`, `button.Content = layer`): a tile with the same two-stop gray gradient as the full dock, corner radius `IconSize × 0.22`, the glyph 5 px inside the tile. Both docks keep the tooltip and automation name, and the compact dock uses the same `AppGridTitle` text, so its tooltip names Ctrl+Alt+Down too. The glyph is checked under the high-contrast themes as it is; no separate variant is added.

**F11 inventory rules.** `AppCatalog.Read` lists `shell:AppsFolder` items (`Name`, `Id` = path or AUMID, `Target` from `System.Link.TargetParsingPath`, only when it ends in `.exe`). It has no shortcut arguments, publisher or Start Menu source, so the rules use only those fields.

1. Keep the existing rules in `IsNoise`: a name containing “uninstall” or “kaldır”; an id starting with `http`; an id with a document extension.
2. Add: a name containing `readme`, `release notes`, `license agreement`, `user guide` or `documentation` (case-insensitive) is excluded.
3. Add: an entry whose id contains no `!` (not packaged) and whose `Target` is set but not found on disk is excluded as orphaned.
4. Add: two entries with a non-null `Target` that is the same (case-insensitive) and the same name keep the first. Entries without a `Target` (Store apps) are never merged by this rule, and `Read` already removes repeated ids (the `seen` set). Entries with the same name and different targets both stay, with no publisher suffix.
5. Installed web apps stay identified by `InstalledApp.IsBrowserApp`. `.bat` and `.cmd` targets are not supported (the `.exe` rule stays).

Make `IsNoise` `internal`, and add `internal static List<InstalledApp> Filter(IEnumerable<InstalledApp> apps, Func<string, bool> fileExists)`, a pure method that applies rules 1–4 and that `Read` calls; `InternalsVisibleTo` already exposes it to `Tests/AppCatalogFilterTests.cs`. Keep the last successful list in a static field and return it whenever a read produces an empty list and the field is not empty, including after the exception path (`AppCatalog.cs:94`) and a missing `Shell.Application`. The catalog is read when the grid opens and on the existing manual refresh; no install or uninstall watcher is added.

**F12 menu additions ([should-ship](#release-scope)).** `AppGrid` already has a selected icon: `_selected`, `Select`, `Step` and `Vertical`, with the arrow keys moving the highlight (`OnKey`, line 1154) and Enter opening it (the search-box handler, lines 441–446). In `AppGrid.cs`:

- Extract the body of `OnMenu` (line 1220) into `bool ShowMenu(FrameworkElement cell, PlacementMode placement)` (the entry is `cell.Tag`; it returns false when no items exist, and `OnMenu` then does not set `e.Handled`), so the mouse handler and the keyboard use one menu.
- In `OnKey` (hooked to `PreviewKeyDown`, line 580), add `Key.Apps` and, for Shift+F10, `e.Key == Key.System && e.SystemKey == Key.F10` with Shift held (WPF reports F10 as `Key.System`): when `_selected` is set and `_tiles.TryGetValue(_selected, out var tile)`, call `ShowMenu(tile.Element, PlacementMode.Bottom)` and mark the key handled.
- Add three commands after “Show location”: **Copy path** (for a desktop app with a `Target` that is not a browser app; copies the path), **Properties** (same apps; opens the shell Properties dialog through `ShellExecuteEx` with the `properties` verb and `SEE_MASK_INVOKEIDLIST`, declared in the new `Services/ShellProperties.cs`) and **Uninstall** (any app; asks `AppGridUninstallConfirm`, then opens `ms-settings:appsfeatures`). The browser-app rule stays: “Run as administrator”, “Show location”, Copy path and Properties are hidden for installed web apps.

Touch long-press, “New window”, “Hide”, “Manage hidden apps” and the dock-icon menu for the All Apps button (dock menus live in `DockWindow.Actions.cs` and `MainWindow.DockMenu.cs`) move to 1.1.7. `StartMenuWindow.xaml.cs` `OpenAppMenu` (line 406) is not changed. Verify the menu with the mouse and with Shift+F10, that Uninstall asks before it acts, and that the highlight stays on the same icon after the menu closes.

### Clock spacing and styles

**F13.** Replace the approximate widths (`Widgets/ClockWidget.cs:35`, `_time.MinWidth = FontSize * 2.9`; line 120, the `_seconds.MinWidth` formula) and the negative date margin (line 45) with measured sizes from a new pure helper in `Services/ClockLayout.cs`: `internal static (double Time, double Suffix) ReservedWidths(bool use12, bool seconds, IReadOnlyList<string> timeSamples, IReadOnlyList<string> suffixSamples, Func<string, double> measureTime, Func<string, double> measureSuffix)`. The caller builds the sample strings in the active digit set and language (`TimeFormat.Digits`, the current AM and PM strings) and supplies the two measuring functions, which close over the font sizes (18 and 9.5 in `ClockWidget`). The helper returns the widest `timeSamples` entry (“00:00”, “88:88”) for the time block, and for the suffix block the widest `suffixSamples` entry when `use12` is on plus `measureSuffix("88")` when `seconds` is on. `ClockWidget` supplies functions built on `FormattedText` and applies the results. Set the date row’s top margin to 0. Keep the whole tile centered on every edge so neighboring icons stay still.

**F14 styles in 1.1.6.** Two styles, stored as `Preferences.ClockStyle` (0 = Stacked date, the default and the current look; 1 = Compact: time, AM/PM and seconds when the seconds setting is on, and no date), backed by `TimeFormat.ClockStyle` in the same way as `DateStyle` (`Preferences.cs:37`). Existing users keep Stacked date. `TimeFormat` gets `internal static event Action? StyleChanged`, raised by the `ClockStyle` setter. `ClockWidget` subscribes, sets `_lastTime = ""` (`UpdateClock` returns early when the time text is unchanged, line 116) and calls `UpdateClock`, so a style change shows at once; it unsubscribes where it stops `_timer`. A **Clock style** combo box sits beside `TimeFormatBox` on the General tab (`SettingsWindow.xaml:70`; XAML name `ClockStyleBox`, label `{local:Loc ClockStyleLabel}`, handler in `SettingsWindow.DockFeatures.cs:36–37`) and next to the date-style control in `AppOptionsPanel.cs:70–71`, which labels it with `UiText.Get("ClockStyleLabel")`. Each item shows an example built from the current time with `TimeFormat.HourMinute` (for example “14:05” and “14:05 / Mon 3”, or “2:05 PM” in 12-hour mode), and the choice applies immediately through `app.Change`, as `TimeFormatBox` does. There is no separate preview tile. The dock row’s height is set by the tallest widget, so Compact must not move neighboring icons; check this on every edge. The other four styles (Seconds emphasis, Analog mini, Minimal text and Dual city, which needs a second-city setting) follow in 1.1.7.

Tests in `Tests/ClockLayoutTests.cs` call `ReservedWidths` with fake measuring functions and sample lists: 12 and 24 hours, seconds on and off, and sample lists built with Latin and with Arabic digits (a separate assertion checks `TimeFormat.Digits`). The reserved widths must not change between 09:59 and 10:00, noon and midnight for a given style. Long dates and a narrow vertical dock are manual checks.

### Top-right USB glass toast

- **Detection** (`Services/UsbDeviceWatcher.cs`, started from `App.xaml.cs` next to `UsbStorage.StartWatching`, line 175, and stopped in `OnExit` next to `UsbStorage.StopWatching`, line 371). Use one WMI watcher per kind, each `WITHIN 5`:
  - Storage: `__InstanceCreationEvent` for `Win32_DiskDrive` where `InterfaceType = 'USB'`. One physical drive creates one such instance, which avoids the several `Win32_PnPEntity` rows a USB plug-in produces.
  - Other devices: `Win32_PnPEntity` where `DeviceID LIKE 'USB%'` and `PNPClass` is `WPD` (phone or media device) or `MEDIA` (USB headset or audio device). Hubs, HID and everything else are not announced. Group duplicate events by device identity within five seconds. Allow two devices with the same display name to appear separately. The `MEDIA` match for headsets has not been tried on a real device; the manual test below decides whether it works. If no event arrives for a headset, remove the Audio kind and `UsbToastAudio` from 1.1.6 and record that in the test report.
  - At startup, record the devices already present and do not announce them. A device that disconnects and reconnects within 2 seconds counts as one arrival. The WMI polling interval affects idle CPU: if the baseline shows more than 0.5% extra, raise it to `WITHIN 10`.
  - The classifier is `internal static UsbKind Classify(string? interfaceType, string? pnpClass)` returning `Storage`, `Phone`, `Audio` or `None`, covered in `Tests/UsbDeviceClassifierTests.cs`.
- **Toast** (`UsbToast.cs`, a new small frosted window; `NotificationBanner` is not changed, because its `BannerCard` is built only from an app notification, with a reply button and an app-opening click). It follows `BannerCard`’s window setup (`GpuTransparency.Prepare`, no taskbar entry, no activation, topmost), is 340 px wide and sits at `SystemParameters.WorkArea.Right - 340 - 16` from the right and `WorkArea.Top + 10` from the top; a second toast stacks below the first, at most two at once. Confirm on a PC with the top bar enabled that it does not overlap it, and, if it does, set the top offset to the top bar window’s bottom edge plus 8 px. It disappears after 8 seconds unless the pointer is over it; the timer restarts while `UsbToastPreparing` shows and again when the drive letter is found. A third arrival removes the oldest toast. A toast suppressed by a full-screen app is dropped, not deferred. Style it like `BannerCard` (`NotificationBanner.cs`): corner radius 16, padding 12/10/14/11, the theme resources `TextPrimary` and `TextSecondary`, and `WidgetPillButton` for its buttons.
- **Content.** Device name, kind (`UsbToastStorage`, `UsbToastPhone`, `UsbToastAudio`) and, for storage, the drive letter and free space (`UsbToastFree`). There is no drive-letter event, so after a storage arrival resolve the arriving disk’s partitions and their mounted volumes every 500 ms for up to ten seconds. Use `DriveInfo` only on drive letters linked to that disk. Show one toast per disk. If several volumes are ready, offer a drive-letter choice under Open. Recheck the disk identity before opening or ejecting and dismiss stale actions on removal. Until then the toast says `UsbToastPreparing`, and if none appears it shows the name only. Storage gets **Open** (opens the drive, when a letter was found), **Safely eject** and **Dismiss**. Eject uses `UsbStorage.Read()` and `UsbStorage.Eject`; the button is shown only when `Read()` returns a `Drive` whose `InstanceId` matches the disk’s `PNPDeviceID`, so a non-removable USB disk gets Open and Dismiss only. Other devices get **Device settings** (opens `ms-settings:connecteddevices`) and **Dismiss**. Never open a drive automatically. If ejection fails, show `UsbToastBusy`. Do not take focus.
- **Suppression.** Use `NotificationBanner.IsFullScreenAppInFront()` and the `NotificationBanners` setting (`WidgetOptions.NotificationBanners`). Dockhaven 1.1.5 has no quiet-hours setting, so none is added, and the event is not written to Notification Center, which only lists Windows notifications.
- **Tests.** The classifier above, then manual and labelled so: a flash drive, multi-partition drive, phone, headset, rapid unplug, locked drive and two simultaneous arrivals with the same display name and a drive letter reused after unplugging. Verify that Open and Eject act on the intended physical device.

## 5. Copy and move progress across Dockhaven

**Release split.** 1.1.6 ships progress inside Dockhaven Files only (F16). The dock ring and Alt+Tab views (F17, F18) wait for 1.1.7 and start only if the spike below passes. Cancel, retry of unfinished items, and live “canceling” and “waiting for a decision” states are not in 1.1.6: Windows’ own progress window owns cancel and conflict prompts, and neither API reports them while the operation runs. Whether the operation was aborted is read only after it ends.

**Spike (first task of phase C, at most three days).** Windows stays responsible for file operations, conflict prompts and undo. Files uses `SHFileOperation` (`Files/FileOperations.cs:51`, declaration at line 200; a second call and declaration are in `MainWindow.Shortcuts.cs:245,535`). Build a copy and a move on `IFileOperation` with its progress sink, on the existing background thread set to a single-threaded apartment. [Windows file operations](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-ifileoperation) · [Progress callbacks](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-ifileoperationprogresssink)

- **Pass:** progress callbacks arrive, native conflict dialogs still appear and Undo still works. Then build F16 on `IFileOperation`.
- **Fail:** keep `SHFileOperation` and its native dialog.
- **Spike result (2026-12-14): passed.** The transfer spike confirmed IFileOperation progress and the native conflict dialog. The separate Explorer Undo check verified the actual engine for copy and move before sending Ctrl+Z. Undo restored the expected files for both IFileOperation and SHFileOperation on this Windows 11 PC. The default remains Auto, with Classic available. See the [test report](docs/test-report-1.1.6.md).
- **Interop on success.** In `Files/FileOperationInterop.cs` follow the method order, signatures and return values in Microsoft’s published header for the interfaces below and `SHCreateItemFromParsingName`. These identifiers were verified during this plan update. [Windows SDK shell declarations](https://github.com/microsoft/win32metadata/blob/main/generation/WinSDK/RecompiledIdlHeaders/um/ShObjIdl_core.h)

| Declaration | Identifier |
|---|---|
| `FileOperation` class | `3AD05575-8857-4850-9277-11B85BDB8E09` |
| `IFileOperation` | `947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8` |
| `IFileOperationProgressSink` | `04B0F1A7-9490-44BC-96E1-4296A31252E2` |
| `IShellItem` | `43826D1E-E718-42EE-BC55-A1E261C37BFE` |

Use the current owner window and operation flags, including undo, folder creation and same-folder collision handling. Keep deletion on the current Windows path. Disconnect the progress sink and release operation resources on success, cancellation and failure.

**Transfer record.** In `Files/TransferProgress.cs` track `Id`, `Kind`, `Sources`, `Destination`, `State`, `ItemsTotal`, `ItemsDone`, `WorkTotal`, `WorkDone`, `Error` and `StartedAt` per job. Use `Changed(job)` and `Removed(job)` events. Create one job per nonempty request. Count each successfully completed top-level source once, including a folder copied as a tree. Record skipped or failed source outcomes separately. Child callbacks and estimated work points never increase the source count.

**Final state.** Unit-test the pure `ResolveFinalState(int resultCode, bool aborted, int itemsDone, int itemsTotal, bool comPath)`. Use the operation result and the first per-item error, and always inspect the abort flag. For a nonempty request, first return Partly completed when the COM path confirms some but fewer than all sources succeeded. Otherwise return Canceled for an abort, Failed for a nonzero result or incomplete COM source count, and Done for the remaining successful cases. Preserve any underlying error for diagnostics. A skipped source cannot count as a success. Keep the existing `Task<bool>` return type and return true only for Done. [Windows completion semantics](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperation-performoperations)

**State updates.** Use `FilesTransferPreparing`, `FilesTransferWorking`, `FilesTransferDone`, `FilesTransferCanceled`, `FilesTransferPartial` and `FilesTransferFailed`. One `TransferList.Update(job, change)` dispatches UI mutations in order. Ignore progress arriving after a terminal state. Publish the final state before completing the caller’s task. Remove terminal jobs after five seconds and stop the timer when empty. In unit tests without a dispatcher, apply changes inline and exercise removal explicitly.

**Integration.** `FilesWindow.Operations.cs` creates one job at the paste and drop entry points and passes it through the optional final `TransferProgress? job = null` parameter of `FileOperations.CopyAsync` and `MoveAsync`. Both `RunAsync` and `RunComAsync` use the same final-state rule, including exceptions during setup. On the COM path, capture the per-item and abort results on the operation thread before dispatching the final snapshot. Keep Windows in charge of conflict prompts and cancellation. Never repeat a partially executed operation through the other API.

**Update interaction.** In phase C, expose `TransferList.HasActiveJobs` for preparing and running jobs. During transfer activity, defer an automatic restart and give manual requests a clear retry message. Recheck the guard immediately before shutdown. Exercise an update with a stalled network copy and with two transfers ending at different times.

- **Fail branch:** show Working until `RunAsync` returns. A zero result with no abort means the shell finished. Show the number of requested sources and leave the percentage and per-item results hidden because this API provides only an aggregate outcome. Keep the native progress window.
- **Pass branch:** the sink updates `WorkDone` and `WorkTotal` from `UpdateProgress`, so a percentage is shown; use the final-state rule above to combine cancellation, errors and completed sources.

| Surface | Release | Behavior |
|---|---|---|
| Dockhaven Files | 1.1.6 | A progress strip at the right end of the status line at the bottom of the Files window: change the `statusLine` border (`Files/FilesWindow.cs:171`) so its child is a `DockPanel` with the strip docked right (on the Pass branch a 120 px determinate bar, on the Fail branch the text `FilesTransferWorking` and no bar; visible only while a job exists) and `_status` filling the rest. Clicking the strip opens a `Popup` anchored to the strip with one row per job: “{first source name} → {destination folder} · {state}”, and the item count (`FilesTransferItems`). |
| Dock icon | 1.1.7, if the spike passes | A progress ring with a task-count badge on the Files icon while a transfer runs. Click reopens the transfer list. |
| Dockhaven Alt+Tab | 1.1.7, if the spike passes | Progress on the owning Files window. If that window closes, one Transfers tile stays while work continues. Selecting it restores the list. |

- Delay any animation for the first 400 ms. On the Pass branch, preparing shows an indeterminate bar and, once estimates exist, a determinate fill; at completion a checkmark for 1 second. Reduced motion uses text and a static bar.
- Windows reports estimated work units, so show an estimated percentage. Show bytes, speed and ETA only when measured. [Microsoft progress semantics](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperationprogresssink-updateprogress)
- Manual test list, using temporary folders:
  - Keyboard paste and drag-and-drop in Files. Check that the separate dock shortcut path still works with its native dialog.
  - Same-drive move and cross-drive copy.
  - A large folder and a file conflict.
  - Cancellation, access denied and disk full.
  - A disconnected USB drive and network loss.
  - Verify the final state against each source and destination. After a partial move, confirm each transferred item exists intact at the destination and each unfinished source is recoverable. Test a skipped conflict, nested folders, a late progress callback and two simultaneous jobs.

Files: see [File boundary for 1.1.6](#file-boundary-for-116). In 1.1.7 add `AltTabSwitcher.cs`, `AltTabGrid.cs` and `DockWindow.cs`.

## 6. Glass, motion and wallpaper

### Glass across Dockhaven

**Release 1.1.7.** The baseline already has `Services/Widgets/GlassLook.cs`, `Services/Widgets/WallpaperGlass.cs`, `GlassDialog.cs`, `Services/ScreenGlass.cs`, `MainWindow.DockGlass.cs`, `Design/Theme.xaml` and `Design/Palettes/*`. Extend these. The first task of that release is a list of which surfaces below already use them. Add shared surface values (brush, tint, border, shadow, corner radius, opacity) as named resources in `Design/Theme.xaml`, with three quality levels — **Full glass**, **Frosted** and **Solid** — stored as one setting key whose name the owner approves in the 1.1.7 specification.

- Apply to both docks, top bar, island, widgets and their popups, Start, All Apps, Quick Search, Settings, About, Files, Alt+Tab, context menus, notifications, Control Center and dialogs.
- Raise tint opacity under dense text and menus. Avoid nested live blurs. Keep content, icons and selection marks sharp. Respect Windows transparency, high contrast and battery saver. Use a solid fallback if capture fails. [Microsoft acrylic guidance](https://learn.microsoft.com/en-us/windows/apps/design/style/acrylic)
- Test over a white page, black desktop, high-detail photo and moving video. Target 4.5:1 for normal text and 3:1 for large text and essential control boundaries. Check readable focus and selection on every surface. [WCAG contrast](https://www.w3.org/WAI/WCAG22/Understanding/contrast-minimum.html) · [Non-text contrast](https://www.w3.org/WAI/WCAG22/Understanding/non-text-contrast.html)

### Cat refinement and animation

**Release 1.1.7.** The cat is already 3D (`Services/DockCat.cs`). Refine its silhouette for small sizes so ears, paws and tail stay recognizable at 24 px, and add tuxedo, ginger and silver coats. F20 is a refinement, not a rebuild.

| Behavior | Motion and trigger |
|---|---|
| Roaming | Walk with alternating paws, turn in about 300 ms, trot in short bursts and stop near the edge. |
| Idle | Sit, blink, groom a paw, flick an ear, stretch, curl up, sleep and wake. |
| Curious | Follow the pointer briefly, peek around an icon or hop over a separator. |
| Events | Wave on first appearance, perk up for a USB arrival and tap with a paw for 400 ms when a transfer finishes. |

Timings in this section are starting values; the advisors review them for 1.1.7 against the cat’s idle CPU target. Use elapsed time for movement. Blend poses, leave at least 20 seconds between idle behaviors and 60 seconds between event reactions, and keep interactions click-through. Avoid covering hovered labels and menus. Keep the cat upright on vertical docks. Add three activity levels, Quiet, Playful and Off, with a still pose when reduced motion is on. They are the same setting as F21’s reduced-motion options, not a second one. Pause when hidden, locked or in full-screen mode. Test all four edges, auto-hide, dock resizing and rapid pointer movement.

Start in `Services/DockCat.cs` and `Services/DockEffects.cs`.

### MotionBGS live wallpaper library

**Release 1.1.8.** MotionBGS is the candidate source of online live wallpapers, pending the written approval described below. Only the local library is in scope for 1.1.8. Local video import works offline. The existing still-image gallery (`Services/WallpaperGallery.cs`, Bing stills only) is a separate feature and offers nothing reusable for video. [MotionBGS](https://motionbgs.com/) · [4K collection](https://motionbgs.com/4k/)

**What is not decided.** No public catalog API or permission to reuse MotionBGS thumbnails, previews or videos is documented in the pages reviewed on 13 December 2026 ([FAQ](https://motionbgs.com/page/faq), [About](https://motionbgs.com/page/about)). Until MotionBGS confirms in writing the integration method, permitted media use, credits, cache limits and request frequency, Dockhaven does not download from MotionBGS, does not copy its thumbnails and does not run automatic synchronization. The project owner contacts MotionBGS before the 1.1.8 specification is finalized. If they decline, 1.1.8 ships the first delivery below unchanged and F25 and the picker are closed.

#### First delivery · Local library, no downloads

1. Settings → Live Wallpapers gets **My videos**, **Favorites** and **Recently used**, plus **Browse MotionBGS**, which opens the official site in the default browser. Dockhaven does not list MotionBGS wallpapers itself.
2. **Import video** (or drag and drop) reads the file’s real dimensions, duration, size and frame rate and shows them. The user assigns one file per display with Fill, Fit or Span. Generate thumbnails locally. Allow favorites, filters and playlist rotation (F24). Removing a library entry never deletes the user’s original file.
3. **Display identity.** Remember each display’s choice by its Windows monitor device path from `QueryDisplayConfig`, falling back to EDID manufacturer, product and serial when no path is available. Never key by display index. If a display disappears, keep its entry and reapply when it returns.
4. If an imported file moves or becomes unreadable, offer Locate and keep the last playable background. Pause on lock, battery saver and full-screen playback. Offer **Restore previous** after applying.
5. Test HD and 4K playback, right-click, drag selection, Explorer restart, two displays, offline launch, an interrupted import, a moved file and monitor reconnection. On low-power hardware, warn when a 4K file’s preview drops more than 5% of frames and let the user pick a different file.

#### Second delivery · Resolution picker and catalog (only after written approval)

- For each wallpaper show only variants whose dimensions are verified from the provider’s data, such as **1080p · 1920 × 1080** and **4K · 3840 × 2160**, with file size and frame rate when available. Recommend the largest size that does not exceed the display’s resolution; let the user choose another. A filter change, battery saver or catalog refresh keeps the choice.
- Remember the variant per wallpaper and per display (same display key as above). For Span, show that one resolution applies to the whole desktop. Keep Fill, Fit and Span separate from source resolution.
- **Change resolution** reuses a matching local file or requests only the selected version. If it is unavailable, offer another size or Cancel. Switch only after the new file validates and plays.
- Refresh metadata daily or on demand within provider limits and keep the last successful catalog during outages. Download full videos only after selection or opt-in, and not on metered networks. Validate source, file type, size and playable dimensions; check a provider checksum when one exists; stage files before activation; cap the cache at a size set in the specification; never evict the active wallpaper.
- Tests: mixed displays, HD-only entries, a mismatched import, low battery, interrupted downloads, offline playback, monitor reconnection, restart, and that selecting 1080p never downloads the 4K file.
- Starter listings for testing only. Resolutions as seen on 13 December 2026, to be re-checked before use: [Night Sky](https://motionbgs.com/night-sky) (1920 × 1080 and 3840 × 2160), [Mountain Landscape](https://motionbgs.com/mountain-landscape) (1920 × 1080).

Files: `Services/LiveWallpaper.cs`, `SettingsWindow.xaml` and new library files named when 1.1.8 is specified.

## 7. Harbor D across Dockhaven

**Approved design — A · Harbor D.** A folded glass ribbon forms the letter D. The lower edge becomes the dock, with a single raised app tile inside the letter.

![Dockhaven Harbor D with a folded glass ribbon and a white wordmark on navy](docs/images/harbor-d.png)

| Element | Color | Use |
|---|---|---|
| Navy | `#08132C` | Background for the full wordmark |
| Sky | `#6FB8FF` | Glass edge and reflected light |
| Violet | `#7C5CF2` | Ribbon and raised app tile |
| Rose | `#F0629E` | Narrow highlight along the fold |

Use the complete horizontal artwork for wide headers, with the white wordmark on navy in both light and dark themes. At 48 px and below, use the D alone; the D and the tile must stay distinguishable at 16 px in a side-by-side review. In 1.1.7 map the four colors into `Design/Palettes/*.xaml` and `Design/Theme.xaml` as named brushes. The Recovery icon is the standalone D on a rose (`#F0629E`) background, so it is recognizable beside the app icon.

### Product-wide design requirements

Use shared theme resources for typography, colors, spacing, corner radii, glass, icons, focus outlines and animation timing. From 1.1.7, use the named brushes and corner radii in `Design/Theme.xaml` on every surface in the table below. In 1.1.6 only the Windows integration and Distribution rows change. Preserve user-selected themes, high contrast, reduced motion, third-party app icons and native Windows dialogs.

| Area | Required coverage |
|---|---|
| Dock and launcher | Compact and full docks, top bar, island, Start, All Apps, Quick Search, tooltips, menus and window previews |
| Everyday tools | Dock and desktop widgets, widget gallery, cards, Control Center, Notification Center, USB toasts and Phone Link |
| Windows and overlays | Files, file previews, transfer progress, every Alt+Tab style, Settings, About, wallpaper library, dialogs, error and update states |
| Windows integration | Executable and window icons, taskbar pins, Start and desktop shortcuts, notification identity and Windows Installed Apps |
| Distribution | Installer, uninstaller, installed and portable builds, distinct Harbor D Recovery icon, updater and recovery screens |
| Public materials | README, documentation, screenshots, feature tour, release graphics and promotional assets |

### Documentation

- Already done in the working tree (uncommitted, not part of 1.1.5): the Harbor D [README banner](docs/images/harbor-d.png) without the review swatches, and the updated [README](README.md) with installer and portable downloads and the logo story. Commit them with 1.1.6.
- **F27** Review GitHub rendering in light and dark themes at desktop and mobile widths before publication.
- **F32, if selected later** — Add an illustrated MotionBGS import walkthrough once the feature ships, using footage cleared for publication.

### Windows artwork (D1 in 1.1.6)

- **F28** Redraw the approved symbol in `Assets/Dockhaven.svg` (the app icon) and `docs/images/logo.svg` (the README wordmark), and add `docs/images/logo-d.svg` (the D alone) and `docs/images/logo-mono.svg`. Trace the approved `docs/images/harbor-d.png`; the pass check is the exported 256 px PNG laid over it with a difference of at most 2 px at the edges. Check the D and tile at 16, 24, 32, 48 and 256 px.
- **F29** Render PNGs from `Assets/Dockhaven.svg` at 16, 24, 32, 48, 64, 128, 256, 512 and 1024 px into `docs/images/icons/` with `inkscape --export-type=png --export-width=<size>`. Build `Assets/Dockhaven.ico` and `Assets/DockhavenRecovery.ico` with `python tools/make_ico.py <png folder> <output.ico>`, a small Pillow script that packs the 16, 24, 32, 48, 64, 128 and 256 px PNGs; the Recovery icon is `docs/images/logo-recovery.svg` (the D from `logo-d.svg` on a `#F0629E` square), rendered into `docs/images/icons-recovery/` at the same sizes. Export `Assets/Icons/app.png` at 256 px. At the start of D1 check that `inkscape --version` and `python -c "import PIL"` both work. Check that the D and tile are distinguishable at 16 px on light, dark and high-contrast desktops. Dockhaven 1.1.5 has no tray icon of its own, so none is exported.
- **F30** Update the shared icon files and every consuming surface. Replace `Assets/Dockhaven.ico` and `Assets/Icons/app.png`. Point the Recovery build at `Assets/DockhavenRecovery.ico` by changing the `/win32icon:` switch in the `PublishRecovery` target (`Dockhaven.csproj:38`). In `installer/Dockhaven.iss`, `SetupIconFile` keeps using `Assets\Dockhaven.ico`, `UninstallDisplayIcon` keeps `{app}\Dockhaven.exe`, and the Recovery shortcut in `[Icons]` (line 53) gets `IconFilename: "{app}\Dockhaven Recovery.exe"`. Check the other icon uses in `AboutWindow.cs` (lines 38 and 58), `SettingsWindow.xaml` (line 38) and `Widgets/PhoneLink.cs` (line 74). Regenerate `docs/images/logo.png` from `docs/images/logo.svg`, and update the README sentence that says to “still use the earlier icon”. `docs/images/social-preview.png` stays until 1.1.7.
- **F31** In 1.1.6, audit the Windows integration and Distribution rows above; the other rows are audited in 1.1.7. Use light, dark and high-contrast themes, Arabic RTL, reduced motion and mixed display scales. Check the released binaries and shortcuts after clean install and upgrade. Verify that old icon caches refresh and pinned shortcuts still work.

## 8. Fifty optional dock add-ons

A ★ marks an add-on suggested in the original proposal; it does not change what is selected. 31 of the 50 add-ons are ticked. All of them ship from 1.1.9 onward in themed batches. [Back to core features](#choose-features)

**Where each selected add-on starts.** File names were checked to exist in the 1.1.5 tree; what each file already does was not. Read the file before specifying the add-on and write the difference. Three add-ons need a decision before any work: **A18** (a PDF library is a new dependency), **A44** (translation provider and what text leaves the PC) and **A50** (licensed audio files).

| Add-on | Candidate start file (names checked, behavior not) | Expected work (unverified) |
|---|---|---|
| A02 | `Services/Widgets/AudioSessions.cs`, `VolumeWatcher.cs`, `Widgets/AppVolumeWidget.cs` | Extends. Output switching is new behavior |
| A03 | `Services/Widgets/AudioSessions.cs`, `Services/Widgets/VolumeWatcher.cs` | New capture-device mute control. Check reuse of the existing audio interop. |
| A04, A27 | `Services/NativeWindowTracker.cs`, `Services/WindowPlacement.cs`, `Displays.cs` | New |
| A05 | `DesktopWidgets/DeskHubs.cs`, `Files/FilesWindow.Panels.cs` (both use `DriveInfo`) | Extends |
| A29, A30 | none found | New |
| A34 | `StartMenuWindow.xaml.cs` (`SetSuspendState`, `shutdown.exe`, lines 494 and 515) | Extends |
| A06, A07, A10 | `Services/Widgets/CalendarFeedService.cs`, `Widgets/ReminderWidget.cs`, `Widgets/TodoWidget.cs` | Extends |
| A09 | `Widgets/StopwatchWidget.cs`, `Widgets/FocusWidget.cs`, `Services/FocusTimer.cs` | Extends |
| A12, A13, A15 | Dockhaven Files (`Files/*`) as host | New |
| A16 | `ControlCenter.cs` (`ms-screenclip:`), `Services/ScreenGlass.cs` (screen capture) | Extends |
| A17 | none found | New |
| A18 | none | New dependency, decision needed |
| A20 | `Widgets/ClipboardWidget.cs` | Extends |
| A24 | `Services/Widgets/WifiNetworks.cs` | Extends |
| A26 | `Services/Widgets/BluetoothBatteries.cs` | Extends |
| A31 | `Widgets/BatteryWidget.cs` | Extends |
| A32 | `Services/Widgets/SystemControls.cs`, `Widgets/QuickControlsWidget.cs` | Extends |
| A33 | none (a search for `SetThreadExecutionState` found nothing) | New |
| A41 | `Services/DockUtilities.cs` (WinGet updates; tests in `Tests/WinGetUpdatesTests.cs`) | Extends |
| A43 | `Widgets/CalcEngine.cs`, `Widgets/CurrencyWidget.cs` | Extends; unit conversion not confirmed |
| A44 | none | New dependency, decision needed |
| A46, A47, A48 | `Services/Widgets/WeatherService.cs`, `Services/PrayerTimes.cs` | New, sharing the location and cache |
| A50 | none | New dependency, licensing decision needed |

A **widget** is a dock or desktop widget that already exists in the 1.1.5 catalogs. A **tile** is the surface an add-on adds to the dock or its popup. F26’s catalog lists add-ons and gives each a switch. A disabled tile starts no timer, watcher or network call, and each add-on’s spec says how to check that.

### Desktop essentials

- [ ] **A01 · ★ Recent Downloads** — Show completed downloads with Open, Reveal and Move actions.
- [x] **A02 · ★ Audio Output Switcher** — Pick a headset, speakers or monitor and show the active output.
- [x] **A03 · ★ Microphone Guard** — Show current microphone mute state and toggle it during calls.
- [x] **A04 · ★ Window Layouts** — Snap open windows into saved arrangements for each monitor.
- [x] **A05 · ★ Drive Space Watch** — Flag low space and show which drives need attention.

### Time and planning

- [x] **A06 · Meeting Launcher** — Show the next calendar meeting and open its join link.
- [x] **A07 · Meeting Countdown** — Show time left in a meeting, with a one-time message five minutes before it ends.
- [ ] **A08 · Time Zone Planner** — Highlight overlapping working hours for chosen cities.
- [x] **A09 · Workday Log** — Start, pause and summarize time spent on named projects.
- [x] **A10 · Daily Agenda** — Combine overdue tasks, meetings and reminders in one ordered view.

### Files and folders

- [ ] **A11 · Folder Watch** — Show new files arriving in a selected folder.
- [x] **A12 · Batch Rename** — Preview and apply numbering, prefixes and date patterns.
- [x] **A13 · Archive Drop** — Drag files onto the tile to create or extract archives.
- [ ] **A14 · File Checksum** — Generate and compare SHA-256 values for dropped files.
- [x] **A15 · Duplicate Finder** — Review identical files in selected folders before removing anything.

### Images and text

- [x] **A16 · Screenshot Inbox** — Browse recent captures, annotate and copy them.
- [x] **A17 · Image Resizer** — Create resized copies using saved dimension presets.
- [x] **A18 · PDF Quick Tools** — Merge, split or reorder local PDFs.
- [ ] **A19 · Text Cleanup** — Paste plain text, normalize spacing or change case.
- [x] **A20 · Snippet Library** — Insert reusable replies and templates with editable fields.

### Network and connectivity

- [ ] **A21 · Network Latency** — Plot latency and packet loss to a selected endpoint.
- [ ] **A22 · Data Cap** — Track network usage against a monthly allowance.
- [ ] **A23 · VPN Status** — Show which configured VPN is connected and open its controls.
- [x] **A24 · Wi-Fi Quality** — Display current signal strength and link speed.
- [ ] **A25 · Connection History** — Record local outage and recovery times for troubleshooting.

### Devices and displays

- [x] **A26 · Bluetooth Quick Connect** — Reconnect a saved accessory and show its battery when available.
- [x] **A27 · Display Presets** — Switch between laptop-only, mirrored and extended displays.
- [ ] **A28 · Monitor Brightness** — Adjust supported external monitors independently.
- [x] **A29 · Keyboard State** — Show Caps Lock, Num Lock and the active input language.
- [x] **A30 · Printer Queue** — Show active jobs, errors and the Windows queue.

### Power and Windows

- [x] **A31 · Battery Health** — Compare full-charge capacity with design capacity.
- [x] **A32 · Power Profile** — Switch supported power modes and see the active profile.
- [x] **A33 · Keep Awake** — Prevent sleep for a chosen interval with a visible expiry.
- [x] **A34 · Sleep Timer** — Schedule sleep or shutdown with an accessible cancel action.
- [ ] **A35 · Update Center** — Show pending Windows updates and restart status.

### Development and updates

- [ ] **A36 · Git Status** — Show branch and changed-file counts for selected local repositories.
- [ ] **A37 · Build Monitor** — Display CI results for pinned projects and link to failures.
- [ ] **A38 · Review Inbox** — Show GitHub review requests awaiting the user.
- [ ] **A39 · Local Service Monitor** — Display status and open logs for selected local services.
- [ ] **A40 · Terminal Profiles** — Launch a favorite shell directly in a saved project folder.

### Everyday utilities

- [x] **A41 · Package Updates** — List available WinGet updates with individual review actions.
- [ ] **A42 · Environment Switcher** — Open a project’s saved editor, terminal and browser combination.
- [x] **A43 · Unit Converter** — Convert length, mass, volume, temperature, data size and speed units offline.
- [x] **A44 · Translation Tile** — Translate selected text on request with the chosen provider.
- [ ] **A45 · QR Reader** — Decode a dropped image or screen selection and preview the result.

### Weather and wellbeing

- [x] **A46 · Air Quality** — Show local air-quality readings and their age.
- [x] **A47 · Rain Alert** — Warn of approaching precipitation for a selected city.
- [x] **A48 · Sunrise and Golden Hour** — Show today’s photography windows and remaining daylight.
- [ ] **A49 · Prayer Quiet Mode** — Temporarily silence selected alerts around chosen prayers and restore the prior mode.
- [x] **A50 · Ambient Sound Mixer** — Mix local rain, café and ocean loops with a sleep timer.

## 9. Release checklist

This checklist is for 1.1.6. Later releases repeat it for their own scope.

**Added for later releases.** 1.1.7: check the remaining Harbor D rows in section 7, glass contrast and the cat’s idle CPU. 1.1.8: assign two different video files to two displays, restart, refresh the library and confirm each display keeps its file and dimensions.

### Dockhaven folder cleanup

- First write an inventory only: the list of candidate paths with sizes, purpose and active references, and send it to the owner. Delete nothing until the owner approves that list. Scope: the `bin`, `obj` and publish folders inside the Dockhaven checkouts and worktrees under `C:\Users\abbas\.t3\scratch\2026-11-30-suggest-features-to-add-to-76394d75` (the checkouts and worktrees themselves are never candidates), downloaded releases, and Dockhaven temporary files. Treat age alone as insufficient evidence for deletion.
- After the first monitored candidate passes and the owner approves the list, delete the files on that list, such as reproducible build outputs, abandoned installer fragments, redundant staging copies, test reports superseded by a later report and duplicate downloads. Compare hashes for duplicates and retain the working rollback package.
- Resolve each target to its absolute path and confirm it belongs to the intended Dockhaven folder. Skip links or junctions leading outside it. Preserve active installations, in-use files, source changes, Git worktrees, the plan, recovery tools, backups, settings, user files, imported media and unverified items.
- Record removed paths and space recovered. Rebuild from clean outputs and repeat launch, upgrade, portable, recovery and user-data checks. Investigate any missing dependency before proceeding.

### Verify the 1.1.6 candidate

- Match the Must and Should items in [Release scope](#release-scope) against the test report. Confirm every inventory row from section 1 has a Pass, Fail or Blocked result. Retest fixes and record any remaining issues. After local qualification, obtain Opus and Astra’s written recommendation and the owner’s release decision. Document any accepted signing or hardware-test gap.
- Set `1.1.6` in `Dockhaven.csproj` and `installer/Dockhaven.iss` before building the candidate. Record the candidate commit and verify both packaged versions. Keep README download links on the last published release through testing and tagging. Tag only the approved commit on `main` as `v1.1.6`. The release workflow validates the tag against the project version.
- For the 1.1.6 icon swap, verify the app and Recovery icons in both editions. Check installer, uninstaller, shortcuts and Installed Apps only for the installed edition. Record any leftover legacy branding.
- Run `dotnet test Tests/Dockhaven.Tests.csproj` (CI runs it in `.github/workflows/build.yml`), the in-app `Checks.*.cs` suite (for example `--check-updater`) and `tools/check_lang.py`. Add or extend: `Tests/UpdateElevationTests.cs` and `Checks.Updater.cs` (F03), `Tests/PrayerTimesTests.cs` (F05), `Tests/CpuTopTests.cs` (F07), `Checks.Features.cs` (F09), `Checks.Weather.cs` (F06), `Tests/AppCatalogFilterTests.cs` (F11), `Tests/ClockLayoutTests.cs` (F13, F14), `Tests/UsbDeviceClassifierTests.cs` (F15) and `Tests/TransferProgressTests.cs` (F16). Right-click with wallpaper, clock sizing, app filtering and transfer outcomes are manual desktop checks recorded in the test report, because they need a real desktop. Hardware cases (USB, phone, second monitor) are manual and labelled as such. Compare the performance measurements with the saved baseline.
- Record both [F03 test paths](#acceptance-tests-for-f03) on the designated PC. Include build versions, user and elevation, launch counts, rollback evidence and the separate production feed check.
- Verify clean install, upgrade with preserved preferences, rollback and recovery. Build one `Dockhaven-Setup-1.1.6.exe` from the `WindowsPortable` output, then test its Install and Portable choices. Confirm both include `Dockhaven Recovery.exe` with the new icon. After tagging, verify the published setup and its size and SHA-256 digest.
- Once the setup is published, verify the downloaded size, SHA-256 digest, version and Recovery contents. Update README to link to that setup and explain how to select Portable. Retain the published 1.1.5 links until the new setup passes verification.
- Update Abbas’s active edition after the published setup passes verification. Preserve settings, confirm the running version and automatic-update preference, and share the setup link and any remaining signing or hardware-test gaps.
