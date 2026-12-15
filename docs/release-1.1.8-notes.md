# Dockhaven 1.1.8 release notes (work in progress)

Job: 3 fixes, security review and bug hunt, 19 features, 7 extras (see the job prompt "Dockhaven 1.1.8 Update Plan"). Everything stays local: no push, no tag, no PR, no GitHub posts.

## Where this work lives

- Repo: the scratch checkout `...\2026-11-30-suggest-features-to-add-to-76394d75\Dockhaven` (origin tigrisloop/dockhaven). The 1.1.8 work is in its own worktree `...\Dockhaven 1.1.8` on branch `release/1.1.8`, cut from `origin/main` = `7e046c7` (release 1.1.7).
- Local `main` in the scratch repo is stale (136 commits behind) and holds 50 uncommitted files of other work. It was **not touched**. The memory note that says "work only in Cloude Projects\Dockhaven" is out of date: that clone is at 1.1.4 and does not contain 1.1.7. Final push commands name the scratch repo.
- `release/1.1.8` has no upstream set (so a plain `git push` cannot go anywhere by accident).

## Baseline on the untouched 1.1.7 base (with only the version bump)

| Gate | Result |
|---|---|
| `dotnet build -c Release` | 0 warnings, 0 errors |
| `dotnet test Tests/Dockhaven.Tests.csproj -c Release` | 581 passed, 0 failed |
| `python tools/check_lang.py` | 37 language files, 0 problems, 30 notes (plural texts not written yet) |
| `Dockhaven.exe --check` | not run yet (see "Decisions": it drives real windows and Abbas's live dock must not be touched) |

## Unreleased work found next to 1.1.7 (not in this release, not merged)

Four local branches in the scratch repo have commits that are not in `origin/main`:
`feat/alttab-quality` (2), `feat/network-drives` (1), `feat/usb-eject-autohide` (2), `feat/start-menu-modern` (2). Start menu and Alt+Tab work overlap with Fix C (Start search). They were left alone. See Decisions.

## Phase 0 audit

Status column: exists / partly / missing, from reading the code at `7e046c7`. "Verify" means the job says only to check it.

| # | Name | Status | Files | Plan |
|---|---|---|---|---|
| 1 | Notification count badges | partly | Services/NativeWindowTracker.cs, Models/TrackedWindow.cs, Models/DockApp.cs, MainWindow.xaml(.cs), Services/Notifications/NotificationFeed.cs, Tests/NotificationBadgeTests.cs | Count per AppId from NotificationFeed, reuse `NotificationList.BadgeText`, keep dot for flashing windows |
| 2 | Folder stacks | partly | MainWindow.Shortcuts.cs (DockSurface_Drop), Widgets/FolderWidget.cs | Per-folder "show as stack" popup reusing the folder grid |
| 3 | Drop file on app icon | exists | Services/DockItemDrop.cs, MainWindow.xaml.cs, DockSettings.DropOnDockItems | Verify only |
| 4 | Force quit | exists | MainWindow.xaml (Tag TerminateDockApp), MainWindow.xaml.cs | Verify only |
| 5 | Window hopper (scroll) | exists | MainWindow.xaml.cs DockApp_MouseWheel, WindowPlacement.Cycle, DockWindow.cs | Verify on extra-display docks |
| 6 | System commands in search | partly | StartMenuWindow.xaml.cs (lock, sleep, restart, shutdown with confirm), MainWindow.Shortcuts.cs (empty bin menu), Services/QuickSearchActions.cs (none of these) | One shared command list for Start and Quick Search; add sign out, hibernate (if available), empty bin; confirm first |
| 7 | Web search keywords | missing | Overlays.cs, Services/QuickSearchActions.cs | New keyword store + Settings editor |
| 8 | Light/dark by sunset | missing | Services/PrayerTimes.cs and weather have sun times but ThemeManager has no auto mode | Local sunrise/sunset formula + Automatic theme |
| 9 | Accent from wallpaper | missing | Services/ThemeManager.cs, Services/LiveWallpaper.cs | Off-by-default setting, WCAG AA guard |
| 10 | Sub-docks | partly | Widgets/AppGroupWidget.cs | Decide extend vs new kind (ADR) |
| 11 | Always on top | missing | only TopBarWindow.cs / TaskbarReplacementSession.cs use topmost | Menu item in dock icon menu and DockWindow.Actions.cs BuildAppMenu |
| 12 | Keep Awake | missing | none | ControlCenter + tray toggle, SetThreadExecutionState |
| 13 | Per-app rules | partly | Preferences.WindowRules (AppWindowRule), Services/WindowPlacement.cs, Services/HiddenApps.cs | Extend rule with hide-from-dock and auto-hide dock |
| 14 | Workspaces | missing | Services/WindowPlacement.cs to reuse | New store + launcher via ShortcutPolicy |
| 15 | Monitor brightness widget | partly (service exists) | Services/MonitorBrightness.cs, ControlCenter.cs | Widget only, no second implementation |
| 17 | Screen text extractor | partly | Services/ClipboardOcr.cs (no region capture) | Region overlay + hotkey + Quick Search command |
| 18 | Wallpaper per virtual desktop | partly | Services/VirtualDesktops.cs (reads CurrentVirtualDesktop), wallpaper library | Per-desktop choice + switch |
| 19 | Shareable theme files | missing | Services/ThemeStyles.cs, ThemeManager.cs | Versioned JSON, validated, preview and undo |
| 20 | Plugin SDK | missing | none | docs/PLUGIN_SDK.md first, declarative JSON v1 only |
| X1 | Bluetooth toast + battery | partly | Services/Widgets/BluetoothBatteries.cs, UsbToast.cs, Services/UsbDeviceWatcher.cs | Share the toast card, one battery source |
| X2 | Control Center redesign | partly | ControlCenter.cs, ControlCenter.Wifi.cs, Widgets/ControlCenterWidget.cs | New module grid with edit mode; keep every function |
| X3 | Remove the cat | exists (to delete) | Services/DockCat.cs, DockEffects.cs ("pet"), Models/DockSettings.cs (CatCoat, CatActivity), SettingsWindow.GlassCat.cs, Tests/CatBrainTests.cs, CatCoatTests.cs, ScreenReaderAuditTests.cs | Delete first (subtract before add), keep old settings loading |
| X4 | Ten 3D wallpapers | missing | Services/LiveWallpaper.cs (user videos only) | WebGL scenes, offline, licence list |
| X5 | Open/close animations | partly | Services/GenieAnimator.cs (minimize/restore), icon bounce in MainWindow.xaml.cs | Choices for open and close; close is hard (window already gone) |
| X6 | Modern brand icons | partly | Preferences.CustomIcons, SettingsWindow.DockFeatures.cs | Bundled set, matching, Original by default |
| X7 | World clocks, any city | partly | Widgets/WorldClockWidget.cs (16 fixed cities, 3 shown), Widgets/ClockWidget.cs, CityPicker.cs, Tests/CitySearchTests.cs | Offline city list + search in the clock card |
| A | Fix A: auto update | partly | App.Updates.cs, Services/ReleaseUpdate.cs, Services/DeElevatedLauncher.cs, Checks.Updater.cs, Tests/UpdateElevationTests.cs | Matrix + root causes; many cells need a person |
| B | Fix B: live wallpaper settings | unknown symptom | SettingsWindow.WallpaperLibrary.cs, WallpaperLibraryPanel.cs, Services/LiveWallpaper.cs | Reproduce first |
| C | Fix C: all Settings and Control Panel items | partly | StartMenuWindow.xaml.cs (_settings, 5 entries), Services/QuickSearchActions.cs (about 12) | One SettingsCatalog |

Not in the job: feature 16 (browser bookmarks).

## Findings that change the plan

1. Control Panel enumeration. `Shell.Application.Namespace` on `shell:::{21EC2020-3AEA-1069-A2DD-08002B30309D}`, `{26EE0668-...}\0`, `shell:ControlPanelFolder` and `ssfCONTROLS` all returned 0 items in this session. Reading the shell folder cannot be relied on here, so Fix C will use a curated list of canonical names (`control.exe /name Microsoft.X`) and `ms-settings:` pages, with localized names written by hand in en/tr/ar.
2. Open issue #24 (Windows 10 tester, 1.1.6): "animations not working" on build 19045; the maintainer already asked which animation. Relevant to Extra 5 and Fix A/B on Windows 10. Backup/Restore was restored in 1.1.7. Issue #8 asks for Windows 10 testing. No Windows 10 PC is available here, so Windows 10 stays "not tested".
3. `tools/translate.py` uses the public Google Translate web endpoint (needs internet, no key). Strings are app UI text only.

## Developer tools from the job prompt (pinned commits fetched, not installed)

Each repo was fetched at the pinned commit into a scratch folder outside the repo and its licence checked (all three MIT): mattpocock/skills `665a2d0`, garrytan/gstack `c2a5f2a`, backnotprop/pstack `58ed5ba`. None is installed into Dockhaven, the installer or the release.

- Skills added during a session do not appear in this session's Skill tool, so the methods are applied by hand (failing test first, root cause first, review each diff, blast-radius check before removing code).
- gstack's `setup` downloads Bun and writes into the host skills folder. That is a global change the job forbids, so it is **not run**; `/review`, `/health`, `/test-audit`, `/careful` are done by hand and recorded here.
- Not run here: any tool step that would push, open a PR or deploy.

## Decisions for Abbas

1. Base: `release/1.1.8` is cut from `origin/main` (`7e046c7`), not from the stale local `main`.
2. The four unmerged branches (`feat/alttab-quality`, `feat/network-drives`, `feat/usb-eject-autohide`, `feat/start-menu-modern`) are not part of 1.1.8. Tell me if they should be merged first; the Start menu one overlaps Fix C.
3. `--check` launches real windows. It will only be run with an isolated settings folder and a separate AppId, never against your running dock.
4. Control Panel list is curated, not read from the shell (see finding 1).
5. gstack is not installed (see above).

## Release log

Entries are added per phase below: what changed, what was verified, what could NOT be tested, manual steps.

### X3 Remove the cat (branch features-quick)

Changed: deleted `Services/DockCat.cs`, `CatBrain.cs`, `CatOptions.cs`, the "pet" effect, the `CatCoat` and `CatActivity` settings, their two Settings rows, their strings in en/tr/ar and 37 language files, and the cat tests. `SettingsWindow.GlassCat.cs` became `SettingsWindow.GlassQuality.cs` (glass quality stays).
Side effect removed on purpose: the effect layer only knew about screen lock because the cat needed it; the other effects never used it.
Verified: build 0 warnings; 562 tests pass (581 before, minus the cat tests, plus 3 in `Tests/CatRemovalTests.cs`); `check_lang.py` 0 problems; grep finds no cat code. New tests prove an old settings file with `CatCoat`, `CatActivity` and `"snow,pet"` loads with no error and keeps snow, and that "pet" alone becomes "off". Old backups are raw copies of the same files, so they load the same way.
Not tested: the dock on screen (no effect redrawn changed), and the README animation `docs/media/themes.webp` may still show the cat (a recording, not changed).
Bug found for the hunt: the test host sometimes does not exit after all tests passed (about 1 run in 6, also on the untouched 1.1.7 base, so not caused by this change).
Manual steps: open Settings, Appearance: the cat rows are gone and the Glass quality row still works. Open Settings, Dock effects: no "Cat" box.

### Fix C One catalog for Settings and Control Panel search (branch fixes-update-wallpaper-search)

Changed: new `Services/SettingsCatalog.cs` with 98 items (59 Windows Settings pages, 14 Control Panel items, 25 Windows tools such as Device Manager, Services, Registry Editor). Quick Search (`QuickSearchActions`) and the Start menu search now both use it; the two old lists (about 12 and 5 entries) are gone. Results show a "Settings", "Control Panel" or "Windows tool" label in both places. Names are in Turkish, English and Arabic by hand and in the 34 other languages by machine translation (`translate.py --missing`, 99 new texts each; native review still wanted, issue 6). Arabic search uses the Start menu's `SearchForm` (alef variants, diacritics and Arabic-Indic digits ignored). Every target is accepted by `ShortcutPolicy.Allowed`, so results can be pinned.
Windows 10 and 11: pages that need Windows 11 (`MinBuild` 22000: Volume mixer, Text input) are hidden on Windows 10; tools whose file is missing (for example `gpedit.msc` on Home editions) are hidden.
Verified: build 0 warnings; 589 tests pass (27 new in `Tests/SettingsCatalogTests.cs`: no duplicate ids or targets, names in three languages, every target allowed and pinnable, build gating, Arabic, Turkish and English queries, short and malicious queries find nothing); `check_lang.py` 0 problems. `Checks.QuickSearch.cs` has three more expectations (power options, programs and features, default apps).
Not tested: the Start menu and Quick Search on screen, `--check`, any item opening on a real Windows 10 PC. Each `ms-settings:` page name was written from memory of Windows 10 and 11 and is not yet opened one by one: see the manual sheet.
Decision: the Control Panel list is curated, not read from the shell. `Shell.Application` returned 0 items for `shell:::{21EC2020-3AEA-1069-A2DD-08002B30309D}` and `ssfCONTROLS` in this session, so it cannot be relied on. Control Panel items that only have a shell GUID (Credential Manager, Devices and Printers) are not included.
Manual steps: open Quick Search (Alt+Shift+Space) and type "power options", "mouse", "programs and features", "environment variables", "region", "default apps", then "الشاشة" and "إدارة الأجهزة" with Arabic selected; press Enter on each and check the right window opens. Repeat in the Start menu search. On Windows 10 check that "Volume mixer" is not listed.

### Fix B Live wallpaper tab

Symptom not described, so I read the code and fixed the three gaps I could show from it. I could not reproduce a failure on this PC (Windows 11 build 26200): the live dock here already runs a wallpaper, and `--check` was not run because its wallpaper test presses Win+D on the real desktop.
Changed:
- **Switch.** The on/off switch was an unapplied edit (it only took effect after Apply), unlike every other control on the page. It now saves and applies at once through the same `CommitWallpaper` path as the library, and shows the saved state again if the write fails.
- **Choose.** It returned silently when the library panel was missing. It now says "The wallpaper library did not load. Close and reopen Settings."
- **No WebView2 runtime.** Before, the failure was only written to the log and the page looked fine but nothing played. `LiveWallpaper.RuntimeVersion()` now probes the runtime once; if it is missing the page shows a note ("needs the Microsoft Edge WebView2 Runtime...") with a "Get WebView2" button (Microsoft's own installer link), and the switch and Choose are disabled.
Verified: build 0 warnings; 590 tests pass (new probe test); `check_lang.py` 0 problems; 3 new texts in all 37 languages (34 machine-translated).
Not tested: the page on screen, a PC without the runtime (this PC has it), Windows 10, Windows 11 24H2 desktop layout, display changes, Explorer restart, drag and drop, playlists, per-display Fit. Existing unit tests for the library, failure handling and removal still pass.
Manual steps: Settings, Live wallpaper: flip the switch, no Apply needed, the video starts and stops; Choose a video; on a PC without WebView2 the note and button show and the switch is greyed. On Windows 10 and Windows 11 24H2 check the video is visible behind the icons and right-click on the desktop still shows the menu.

### Fix A Auto update on Windows 10 and 11, standard user and administrator

Method: read the whole update chain (`App.Updates.cs`, `ReleaseUpdate`, `DeElevatedLauncher`) against the matrix in `docs/update-test-matrix-1.1.8.md`. I could not reproduce failures live: this PC has one admin account with UAC on, no spare PC, no Windows 10. The failures below are found by reading the code and fixed with tests, not seen running.
Changed:
- UAC off or built-in Administrator (no standard token): the update never ran (the user was told to "reopen without administrator privileges", impossible there). Per your instruction it now updates with UAC off too: with no lower token to drop to, the helper uses the same token after checking the shell is the same user, session and logon. The helper still refuses to run elevated whenever a standard token exists, so UAC-on behaviour is unchanged. After the restart there is no "without administrator rights" notice in this mode.
- Started as another administrator: now a clear "different administrator" message.
- Declined or failed administrator prompt on an all-users install: now a message about administrator approval; the old version keeps running (it already did).
- The log line now names the exception type.
Kept as is: digest and size checks, file-transfer guard, pipe ACLs, token checks, no UAC bypass.
Verified: build 0 warnings; 610 tests pass (20 new in `Tests/UpdateFailureMessageTests.cs`); `Dockhaven.exe --check-updater` passes; `check_lang.py` 0 problems; 3 new texts in 37 languages (34 machine-translated).
Not tested: every real update (per-user, all-users, elevated, standard user, UAC off, other administrator), Windows 10. Manual sheet is in the matrix document.
Decision for Abbas: with UAC off there is no way to run the update as a standard user, so the update is refused with an explanation. Allowing the update to run with the same administrator token there would work but relaxes a security check I could not test; not done.
Open: the update path was never run end to end on any PC in this job.

### Phase 1B Security review and bug hunt (branch security-and-bugs)

Full tables in `docs/security-review-1.1.8.md`. Fixed: protocol links from notifications (medium), settings restore write (low), `net.exe` start (low), PhoneShare token compare (low), two static-event leaks (`MainWindow` glass, top bar), and a safety net so environment errors in `async void` handlers no longer close the dock.
Verified: build with warnings as errors 0; 635 tests pass (25 new in `Tests/SecurityHardeningTests.cs`); `SECURITY.md` updated.
Not done or not tested: no external scanner; the two leaks have no automatic test (manual: toggle Advanced dock 10 times, watch memory); `DenyCors` for the wallpaper host and the PhoneShare slot hold-up left open; the intermittent test-host hang at exit is unsolved; the widget subscription growth is unmeasured.

### Phase 2 Quick wins (branch features-quick), so far

- **1 Notification count badges.** `NotificationFeed.CountFor` matches the Windows notification list to each dock app by Windows app id or program path; a red number (1 to 99, then 99+) replaces the old dot, which stays for a flashing window with no counted notification. It follows the Windows list, so clearing in Windows clears it. The screen reader name carries the count. The existing "notification badges" switch turns it off. Decision: it counts all notifications still in the Windows list, not only the ones not yet seen in Dockhaven's bell, so opening the bell does not clear icon counts.
- **3 Drop on icon.** Main dock fine. Gap fixed: extra-display docks ignored "Drop on dock items" and pinned the file instead. Note the setting is off by default.
- **4 End process.** Main dock fine. Gap fixed: extra-display docks had no End process; both docks now share `ProcessTermination`.
- **5 Scroll to cycle.** Both docks do it (`WindowPlacement.Cycle`); no gap found by reading, not run on a second display.
- **6 System commands.** `WindowsCommands`: lock, sleep, hibernate (only when Windows has it), sign out, restart, shut down, empty bin, in Quick Search and the Start menu (and the Start power menu now uses them, one code path). Restart, shut down, sign out and empty bin ask first; nothing runs from typing, only Enter or a click; command rows cannot be pinned.
- **7 Web keywords.** `g`, `yt`, `w` by default; edit in Settings, General (one `keyword = address` per line, only http/https with exactly one `{q}` after the host, the words are percent-encoded, max 30, bad lines flagged and ignored). Saved in the settings file, so backups carry it; a shared file's bad entries are dropped on load.
- **11 Always on top.** Checkable item in the dock icon menu of both dock kinds (state read from Windows, `SetWindowPos`); a window of an app running as administrator gives a clear message. Not added to the window preview cards: a menu there would close the preview when the pointer moves to it. Real-window test passes.
- **12 Keep Awake.** `KeepAwake` uses a Windows power request (released on timeout, on turning off and on exit; Windows also clears it if Dockhaven crashes). Card in the Control Center and an item in the dock menu (there is no tray icon in Dockhaven). The indicator is the Control Center card and a check mark in the menu, plus a message when it starts or stops; there is no always-visible icon.
Verified: build 0 warnings; 731 tests pass; real power request created and released in a test; real window pinned and released in a test.
Not tested on screen: every new menu item and card, the badge on a real notification, drop on an extra-display icon, System commands (nothing was restarted or shut down), `--check`.
Also found: `WeatherRecoveryTests.CachedCoordinatesWorkWhenGeocodingGoesOffline` failed once in three runs (shared state between weather tests); not from this work.

### Phase 3 Medium features (branch features-medium)

- **8 Theme by sun.** `Services/SunTimes.cs` (NOAA solar elevation, daylight when the sun is above -0.833 degrees) and `SunTheme`. Dark at night, light by day; switch in Settings, Appearance (off). Uses the saved **prayer** city's coordinates because the weather city stores none. Re-checked at least every 15 minutes and after sleep or a clock change.
- **19 Theme files.** `Services/ThemeFile.cs`, `docs/THEME_FILES.md`: Import (with Keep/Undo preview), Export, Remove. Untrusted input: 16 KB cap, hex colours only, surfaces must stay opaque enough (alpha >= 0xCC), text contrast >= 4.5, unknown fields ignored, duplicates refused, at most 12 imported looks. Colours only: no glass, effects, dock size or edge.
- **13 Per-app rules.** Which display, maximize on open, hide from dock, auto-hide the dock while the app is in front (`Services/AppRules.cs`, menu "App rules"). Keyed by program path or Windows app id. Step-aside works for the main dock only.
- **15 Brightness widget.** `Widgets/BrightnessWidget.cs` (dock widget, hidden for existing layouts by layout revision 8). No desktop-widget version.
- **X7 World clocks, any city.** Offline search over 34,284 GeoNames cities (`Assets/Data/world-cities.tsv.gz`, CC BY 4.0, credited in THIRD_PARTY_NOTICES). Latin and Arabic-script input. The Settings second clock still uses the curated list.
- **9 Accent from wallpaper.** `Services/WallpaperAccent.cs`: average hue, lightness moved to 4.5:1 on the popup surface. Glass look only, not in high contrast. Still pictures and video wallpapers only through the Windows wallpaper; a live-video frame is not sampled.
- **17 Copy text from the screen.** `ScreenTextGrab`: frozen per-monitor capture, drag a rectangle, Windows OCR, text to the clipboard. Quick Search command; optional hotkey Alt+Shift+T (off; chosen to avoid PowerToys Win+Shift+T).
- **2 Folder stacks.** A pinned folder can open as a grid card (sort by name or date, up to 300 items, drop files in with Explorer's move/copy rules) or in Files. Existing folders keep the old list menu.
- **10 Dock groups.** New dock item kind (a pinned shortcut `dockhaven-group:<id>`), up to 20 groups of 24 apps, composite 2x2 icon. This is deliberately not `AppGroupWidget`, which is a widget-bar tile with at most 4 apps.
- **18 Wallpaper per virtual desktop.** `Services/DesktopWallpapers.cs`: a video, picture or built-in scene per desktop; the desktop id is read from the registry (Windows 11 path tested on this PC; the Windows 10 path is not verified). The engine now also plays still pictures.
- **X1 Bluetooth toast.** `BluetoothWatcher`: toast with name, kind and battery when a paired device connects (devices already connected at start are never announced; 20 s debounce). Switch (on).
- **X2 Control Center.** Edit mode (move up/down, hide, bring back; Shortcuts cannot be hidden) and a Bluetooth devices card with batteries. Layout is saved in settings and so in backups.
- **X4 Ten 3D wallpapers.** Own fragment shaders in `Assets/Scenes/` (aurora, ocean, terrain, synthwave, tunnel, galaxy, nebula, orbs, crystal, clouds) run by a small WebGL page: at most ~1.1 million pixels, 30 frames a second, paused with the existing battery, lock and full-screen rules. Picker in Settings, Live wallpaper (per virtual desktop). Each shader was compiled and looked at in a browser (software GL), not in the real wallpaper window. Ocean, terrain, orbs, crystal, tunnel, synthwave, galaxy and clouds are ray-marched or perspective 3D; aurora and nebula are layered 2.5D.
- **X5 Closing animation.** A window closed from the dock preview card shrinks into its tile (switch, off; needs the genie effect). The picture is taken first, the overlay appears only after the window is gone, so a "Save changes?" question is never covered. Opening already had the genie effect.
- **X6 Modern app icons.** 34 Simple Icons logos (CC0) on a shared rounded tile, matched by program, Windows app id or web address; switch (off); a custom icon always wins; high contrast keeps the originals. Apps with a logo: YouTube, Instagram, WhatsApp, Facebook, Messenger, TikTok, X, Telegram, Spotify, Netflix, Chrome, Firefox, Brave, Opera, Discord, Steam, GitHub, Gmail, Google Maps, Drive, Calendar and Meet, Reddit, Twitch, Snapchat, Zoom, Notion, Figma, Signal, OBS Studio, Pinterest, Threads, Bluesky, Epic Games.
Verified: build 0 warnings; 919 tests pass (new tests for every feature above); `check_lang.py` 0 problems after translating the new texts into 34 languages.
Not tested: any new window or setting on screen (theme import, folder stack, group card, region picker, brightness widget, world-clock search, Bluetooth toast, Control Center edit mode, scene wallpaper, closing animation, modern icons), the hotkey, Windows 10, `--check`.
Decisions for Abbas (Phase 3):
- Edge, VS Code, Office, Teams, Skype, LinkedIn, Slack and Amazon are **not** in the current Simple Icons release (removed at the owners' request); older releases still have them under CC0, but I did not bundle them. Those apps keep their original icons.
- Scenes can be chosen per virtual desktop only; a scene as the normal wallpaper of all desktops is not wired into the library.
- Closing animation covers the main dock's preview card only (the compact dock and the Alt+Tab close buttons close without it); closing with the window's own X is not animated (the picture would have to be kept for every window).
- Modern icons are a switch (Original/Modern) on the main dock; the compact dock keeps original icons.
- Item 9 uses the wallpaper only; item 19 imports colours only; item 17's hotkey is off by default.
- `ClockLayoutTests` depended on test order; fixed with `Tests/TestApplication.cs`. `WeatherRecoveryTests.CachedCoordinatesWorkWhenGeocodingGoesOffline` is flaky on its own.
- No before/after screenshots of the Control Center redesign were produced (the real window was not opened).

### Phase 4 Large features (branch features-large)

- **14 Workspaces.** `Services/Workspaces.cs`. Dock menu, Workspaces: "Save open windows as a workspace" (the open windows, not minimized, not Dockhaven: program or Windows app, display, place and size as fractions of the display's work area, so it still fits another resolution). Open, Open all again, Pin to dock (a dock item that opens it), Delete. Also found in Quick Search and the Start menu search by name or by typing "workspaces". Settings, Dock: rename, open, delete. Opening starts the programs that are not already open (unless "open all again"), waits up to 20 seconds for each window, puts it on its display and place (twice, because programs move their own window just after opening), and says what was placed, what was already open and what failed. Programs running as administrator cannot be moved: listed as failed. Targets must be a full-path `.exe` or a Windows app and pass `ShortcutPolicy` when the file loads and again before each start. At most 20 workspaces of 12 windows. Placement uses `Displays.Move` (the same call as `WindowPlacement`), not its rule code.
- **20 Plugin SDK.** `docs/PLUGIN_SDK.md` was written first (what a plugin can do, loading, security model, the v1 format, a comparison of declarative JSON against loading .NET assemblies with risks, and an out-of-process proposal that is not built). Built: declarative JSON v1 (`Services/Plugins.cs`): Quick Search rows and one shared "Plugins" dock tile with each enabled plugin's panel; two actions only (`open-url`, `copy-text`); no code is loaded. Plugins live in `%LOCALAPPDATA%\Dockhaven\plugins\<id>\plugin.json`; Settings, Plugins lists them, each off until enabled after a warning, the enable is tied to the file's hash (a changed file is off again), nothing is downloaded. Sample: `docs/sample-plugins/hello-links`.
Verified: build 0 warnings; 959 tests pass (28 new for workspaces, 33 for plugins); `check_lang.py` 0 problems after translating the new texts into 34 languages.
Not tested: opening a real workspace (starting programs and placing windows was never run on a PC, only its rules), the dock menu, Settings rows, Quick Search and Start rows, the Plugins tile and the enable warning on screen, a plugin folder with a link inside it, a second display, Windows 10.
Decisions for Abbas (Phase 4):
- Plugins: the desktop-widget capability is documented but not built (only Quick Search rows and the dock panel). Assembly loading stays a proposal; I recommend never loading code in the dock's process.
- A workspace keeps no command-line arguments and no web pages or files (only programs and Windows apps): a window cannot be found reliably for those.
- Programs already open are left where they are (not moved) unless "open all again" is used, which starts a second copy.
- The compact dock (not the Advanced dock) has no workspace menu; Quick Search and Start work with either.
