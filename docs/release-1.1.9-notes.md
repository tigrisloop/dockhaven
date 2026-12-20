# Dockhaven 1.1.9 release notes (work in progress)

Job: 20 features from "Dockhaven: 20 features - 2026-12-16" (job prompt "1.1.9 Update Plan"). Everything stays local: no push, no tag, no PR, no GitHub posts.

## Preflight result (2026-12-16)

- 1.1.8 is **already released and merged into `main`**: tag `v1.1.8`, `release/1.1.8` is an ancestor of `main` (both at `862e627`), `docs/test-report-1.1.8.md` exists, `git status` was clean.
- The five 1.1.8 phase branches (`fixes-update-wallpaper-search`, `security-and-bugs`, `features-quick`, `features-medium`, `features-large`) are **not** ancestors of `main` (history was rewritten before release; backup branch `backup/release-1.1.8-before-dump-removal` exists). Their content is in `main` (checked: `BluetoothBatteries.cs`, `VirtualDesktops.cs`, `PhoneShare.cs`, `SettingsCatalog.cs`, wiki pages). Per the job rule, 1.1.9 starts from `main`.
- Branch `release/1.1.9` was cut from `main` (`862e627`). First commit sets version 1.1.9 in `Dockhaven.csproj` and `installer/Dockhaven.iss`. README download link untouched.
- Repo-local git identity set to the one used by existing commits (tigrisloop noreply). Global git config untouched.
- 1.1.8 decisions still open that touch 1.1.9: see `docs/release-1.1.8-notes.md` "Decisions for Abbas" (items 2 and 3: unmerged branches `feat/alttab-quality`, `feat/network-drives`, `feat/usb-eject-autohide`, `feat/start-menu-modern` are still not merged and are not part of 1.1.9; `--check` drives real windows, so it only runs with an isolated settings folder).

## Tools

Installed 2026-12-16 (clones in `C:\Users\abbas\dev-tools`, pinned): mattpocock/skills 4cf254e (setup-matt-pocock-skills, grill-with-docs, to-tickets, tdd, diagnosing-bugs, improve-codebase-architecture, retro; the older `grill-with-docs` and `tdd` were kept as `*.bak-pre119`), pstack 6bece8d (verification skills, blast-radius, interrogate, arena, principles, unslop), gstack 38a9225 / 1.112.0.0 (replaces the older copy, kept as `gstack.bak-pre119`; its Playwright browser download is not needed for a WPF app). Inno Setup 6 was already installed (`ISCC.exe` in `%LOCALAPPDATA%\Programs\Inno Setup 6`). I do not run `/ship`, `/gstack-ship`, `/land-and-deploy` or anything that pushes.

## Phase 0 audit

From reading the code at `e8b940c`. Island = `IslandWindow.cs` + `MainWindow.Island.cs`; top bar = `TopBarWindow.cs` + `MainWindow.TopBar.cs` (both exist, reuse them).

| # | Name | Status | Builds on 1.1.8? | Files | Plan |
|---|---|---|---|---|---|
| 1 | Liquid Glass lens | missing (no `ShaderEffect`; glass is `Services/Widgets/GlassLook.cs`, `ScreenGlass.cs`, `GlassQuality.cs`) | extends 1.1.8 glass work | MainWindow.DockGlass.cs, GlassQuality.cs | HLSL ShaderEffect + capture excluding own windows; ADR; Phase 2 |
| 2 | MCP server | missing | separate from plugin SDK (`Services/Plugins.cs`) | new Services/Mcp/*, App.xaml.cs (`--mcp`) | stdio JSON-RPC by hand; Phase 3 |
| 3 | Phone notifications + calls | missing | reuses PhoneShare pieces | Services/PhoneShare.cs (HTTP file shelf only) | spike + ADR; Phase 3 |
| 4 | Universal clipboard | missing | same bridge as 3 | new | Phase 3 |
| 5 | Ask AI about window | missing | none | new | Phase 3 |
| 6 | Per-display docks | partly (`DockWindow.cs` extra-display docks share one app list/size; `Services/DisplayIdentity.cs` gives stable IDs) | 1.1.8 scroll-to-cycle, drop-to-open | DockWindow.cs, Displays.cs, DockSettings.cs | per-display settings keyed by DisplayIdentity; Phase 2 |
| 7 | Device Battery Hub | partly (`DesktopWidgets/Kinds/DeviceBatteryWidget.cs`) | 1.1.8 Extra 1 (`Services/Widgets/BluetoothBatteries.cs`) | those + IslandWindow.cs | add laptop battery, phone slot, low alert; Phase 2 |
| 8 | Music-tinted dock | missing | 1.1.8 feature 9 (`Services/WallpaperAccent.cs`, `ThemeManager.cs`) | MediaSessions.cs (already reads media sessions) | Phase 1 |
| 9 | Azkar + verse widget | missing (prayer times exist: `PrayerSchedule.cs`, `PrayerTimes.cs`) | none | DesktopWidgets/Kinds | offline text, Phase 1 |
| 10 | Icon progress bars | missing | none | NativeWindowTracker.cs | needs supported API; likely left out; Phase 2 |
| 11 | Keyboard layout switcher | missing | none | TopBarWindow.cs | Phase 1 |
| 12 | Radial pie menu | missing (only `DockEffects` has "Radial" in a name) | 1.1.8 features 6, 14 (`WindowsCommands.cs`, `Workspaces.cs`) | new Overlays | Phase 2 |
| 13 | Desktops overview | missing | 1.1.8 feature 18 (`VirtualDesktops.cs`: only IsOnCurrent/CurrentId/Read) | VirtualDesktops.cs | Phase 2 |
| 14 | Global menu bar | missing | none | TopBarWindow.cs | spike; Phase 3 |
| 15 | Smart Dock Profiles | missing | 1.1.8 feature 13 (`AppRules.cs`) | new | Phase 2 |
| 16 | Hot corners | missing | none | new, Displays.cs | Phase 1 |
| 17 | Quick Search widgets strip | missing (weather: `Services/Widgets/WeatherService.cs`; media: `MediaSessions.cs`; prayer: `PrayerSchedule.cs`) | none | Overlays.cs, StartMenuWindow | Phase 1 |
| 18 | Edge Beam | missing | same bridge as 3 | new | Phase 3 |
| 19 | Audio output switcher | missing (`VolumeWatcher.cs` has IMMDevice, no IPolicyConfig; `AudioSessions.cs` = per-app volume) | none | ControlCenter.cs | undocumented IPolicyConfig; Phase 1 |
| 20 | Live scores widget | missing | none | new | needs no-account source; likely left out; Phase 2 |

## Decisions for Abbas

1. Phase branches of 1.1.8 are not ancestors of `main` (history rewritten before release). I started from `main`, which holds the released 1.1.8.
2. `--check` on the 1.1.9 portable build (2026-12-16, after features 11 and the hot corner engine): `PASS all checks.` 93 PASS, 2 SKIP (wallpaper click-through needs `DOCKHAVEN_TEST_VIDEO`; Task Manager did not open a window). It used a temp data folder; settings.json was byte-identical afterwards.
3. Audio output switcher uses the undocumented `IPolicyConfig` COM interface (the only way to change the default output). It can break in a future Windows update; the switcher then does nothing and the Control Center is unaffected.
4. Virtual desktops are switched with Win+Ctrl+Arrow key presses (no undocumented interface); desktops cannot be renamed.
5. Left out: 10 (icon progress bars, no supported API), 20 (live scores, no free no-account source, your decision), 3/4/18 (phone bridge, ADR 0003), 14 (global menu, spike), 1 (Liquid Glass lens, not started).
6. Azkar are Quran text only (your decision).
7. Skills installed (mattpocock, gstack, pstack) and Inno Setup was already installed; the installer was built but not run.
8. Restoring a backup removes the `Mcp` and `AskAi` settings from the file, so a user who restores their own 1.1.9 backup must switch them on again.
9. Known, not fixed: the test host crash (also in 1.1.8) and the `CheckStableDockGlass` timing flake.

## Release log

Entries are added per phase below.

### Phase 1 (branch v119-quick), in progress

**11 Keyboard layout switcher: built (widget).** New `KeyboardLayoutWidget` + `Services/KeyboardLayouts.cs`. Shows the layout of the window in front (EN, TR, ع), click = next layout, right-click = menu of all. Switching posts `WM_INPUTLANGCHANGEREQUEST` to the window in front (no key injection). Hidden while one layout is installed. Off by default for existing layouts (layout revision 9, `WidgetIds.AddedIn119`). Strings in tr/en/ar + 37 files. Verified: build 0 warnings, 1000 tests pass (kb tests: labels, wrap-around, one-layout), `check_lang.py` 0 problems. NOT tested: on screen (needs a second layout installed and a real session), Win+Space / Alt+Shift follow (polled every 400 ms). Manual: Settings > widgets > add "Keyboard layout"; switch with Win+Space and watch the label.

**16 Hot corners: built.** `HotCornerEngine` (dwell, once per visit, per-display hit test) + `HotCornerHost` (50 ms timer, only runs while on) + `HotCornerSettings` (saved in `settings.json`, so it is in backups; untrusted values cleaned) + Settings row (switch, hold time 200/400/600/1000 ms, action per corner, switch per display). Actions: nothing, launcher (App Grid), show desktop (Win+D), window overview, Quick Search, lock. Ignored while a mouse button is held or a full-screen app is in front. Radial menu and desktops overview actions come with features 12 and 13. Verified: 1005 tests pass, build 0 warnings, languages 0 problems. NOT tested on screen (needs a real session): corner hold, second display. Manual: Settings > Dock features > Hot corners, turn on, set top-left to Quick Search, hold the pointer in the corner.

**19 Audio output switcher: built.** `Services/AudioOutputs.cs`: lists active outputs (default first) and sets the default for all three roles. In the Control Center the device name above the volume slider is now a button with a menu of outputs (read again on every click, so a new headset appears). A Bluetooth "Hands-Free" twin is hidden when its stereo copy exists (unit-tested rule). Failures show a message and an AppLog line. Verified: listing works on this PC (4 outputs, 1 default); 1011 tests pass. NOT tested: the switch itself (it would change your sound), Windows 10, a Bluetooth headset. The dock's own volume menu was not changed (the Control Center is the place that shows the volume). Manual: Control Center > click the device name > pick another output.

**9 Azkar widget: built (partly).** New dock widget `AzkarWidget`: morning set from Fajr to Asr, evening set from Asr to the next Fajr (prayer times from the same cache the prayer widget uses; fixed 05:00 / 15:30 fallback until they are known), next button, copy button, "show a verse" switch, screen-reader name on the text. Texts: Quran verses from Tanzil (Uthmani), verbatim, offline: Ayat al-Kursi and the last three surahs (the azkar set), plus 8 verses of the moment; source and licence shown in the card and in THIRD_PARTY_NOTICES. NOT included: hadith and the other spoken azkar, because I could not confirm a source with a licence that allows bundling (see decisions). No translations (none licensed). Off by default for existing layouts. Verified: tests (set rules, wrap-around, text integrity), build 0 warnings, languages 0 problems. NOT tested on screen: Arabic shaping and the popup (needs a real session). Not built: a separate setting for the morning/evening boundaries, and the desktop-widget version.

**8 Music-tinted dock: built.** `Services/MusicTint.cs` (`MusicTintWatcher`): while a session is playing, reads its cover (Windows media session thumbnail, 48x48), and `ThemeManager.ApplyAccent` uses it before the wallpaper accent, through the same `WallpaperAccent.Choose` colour picking and 4.5:1 contrast guard from 1.1.8. Changes are collected for 800 ms (no flicker on fast skips); when music stops or is paused the wallpaper/normal accent returns. Off by default (Settings > Appearance, "Colour follows the music"). Not applied in Windows high-contrast mode, nor with non-Glass looks (same rule as the wallpaper accent); the transparency level is never touched, so Reduce transparency is respected. Verified: build 0 warnings, 1023 tests (cover colour readable at 4.5:1 on a dark and a light surface, grey cover gives no accent, old settings load). NOT tested: with real playing music (needs Spotify/browser). NOT done: a smooth colour fade (the accent switches at once; a fade would rebuild the theme many times a second) and the glass tint (only the accent colour follows the music). Manual: turn the switch on, play a song with a colourful cover, watch the accent.

**17 Quick Search widgets strip: built.** `QuickSearchStrip.cs`: weather (the shared `WeatherRefresh`), now playing with a play/pause button (`MediaHub`), next prayer with countdown (`PrayerSchedule` cache + the new pure `NextPrayer`, 12 tests). Off by default (Settings > Appearance, "Info strip in Quick Search"). My choice: the strip is shown only while the box is empty and hides as soon as results appear, so it never takes room from them. It only reuses running services; it adds one 20-second timer while Quick Search is open and everything is released on close. Verified: build 0 warnings, tests pass, languages 0 problems. NOT measured: Quick Search opening time before and after (needs a real session; with the strip off no code of the strip runs, so the default is unchanged) and not seen on screen.

Test host note: the full `dotnet test` run sometimes aborts with "Test host process crashed" (about 1 run in 2 here; also on the released 1.1.8 base, 2 of 4 runs; the partial run passes everything it ran). The blame sequence shows it dies in `TransferProgressTests` (`Files/TransferProgress.cs` creates a `DispatcherTimer` from `Application.Current`). Not caused by 1.1.9. I rerun until a run completes; it goes on the Final pass bug list with a root cause.
4. Audio output switcher uses the undocumented `IPolicyConfig` COM interface (same layout since Windows Vista; it is what Sound settings itself uses). Risk: a Windows update could change it. It is guarded: every failure shows a message and writes a log line, and nothing else depends on it.
5. Azkar sources (searched 2026-12-16). **Sunni: bundled** Seen Arabic "Morning and Evening Adhkar Database" (MIT, follows Hisn al-Muslim, Arabic text + count + source note per item, 34 items). **Shia: partly.** Bundled: Tasbih of al-Zahra (3 short phrases and counts) plus the Quran azkar. NOT bundled: Sahifa Sajjadiyya, Mafatih al-Jinan, Nahj al-Balagha, Al-Kafi hadith: I found no machine-readable source with a licence that allows it (the `mafatih` repo says rights are unverified; ThaqalaynAPI is GPL-3 and scraped from thaqalayn.net; duas.org/basira.center are websites with their own terms). **Hadith (either school): not bundled**: the Sunni collections online (sunnah.com scrapes) have no clear licence for redistribution. Options: (a) you supply texts you have checked or a permission from a publisher, (b) I fetch from a site's API at the user's request instead of bundling, (c) Nawawi's Forty Hadith if you accept a source I name. The widget picks the Sunni or Shia set from the prayer-method setting (Shia methods = Shia set).
6. Azkar morning/evening boundaries (Fajr to Asr) are fixed in code, not a setting yet.
6. Azkar morning/evening boundaries (Fajr to Asr) are fixed in code, not a setting yet.

### Phase 1 result

Branch `v119-quick` merged into `release/1.1.9` (`ed1d80d`, --no-ff). Published portable `--check` on the merged tree (2026-12-16, temp data folder): `PASS all checks.` Built: 8, 9 (verses and Quran azkar only), 11, 16, 17, 19. Tests: 1032 pass (a run sometimes aborts with the pre-existing host crash; rerun).

### Phase 2 (branch v119-medium), in progress

**7 Device Battery Hub: built (partly).** `Services/Widgets/DeviceBatteryHub.cs`: one list = the laptop's own battery + Bluetooth devices from the existing `BluetoothBatteries` (no second Bluetooth reader). Used by the desktop Device Battery widget and the Control Center devices card (both now show the laptop too). Low-battery alert: Settings > Dock features > "Low battery alert" (Off/10/15/20/30 %, off by default); `LowBatteryTracker` gives one message per device per discharge (re-armed by charging or by rising 5+ points above the level; 4 tests); the message uses the existing HUD (the island only shows music, so I used the existing HUD card). A device that does not report a level is not listed (never a guessed number); the "battery not reported" line needs the Bluetooth reader to list those devices, which it does not today. NOT built: the phone entry (needs feature 3, the phone bridge). NOT tested on screen: needs a laptop on battery.

**10 Icon progress bars: left out (decision).** ITaskbarList3 progress is write-only for the app that owns the window; Windows offers no supported call for another process to read it. The taskbar buttons do not expose progress through UI Automation on Windows 10 or 11 (no RangeValue pattern on them), and reading it any other way means injecting into Explorer, which the job forbids. Nothing was built.

**20 Live scores widget: left out (decision).** Every score feed I know that needs no account and no key is either undocumented (ESPN's site API; its terms do not allow third-party apps) or restricted (TheSportsDB's free test key is for personal testing; football-data.org and API-Football need an account and key). The job forbids scraping sites whose terms forbid it and forbids creating accounts. If you pick a provider and make a free key, I can build it with the key kept in DPAPI.

**13 Desktops overview: built, with differences.** `DesktopsOverview.cs` (`DesktopsOverviewWindow`): one card per virtual desktop with its name (read from the registry; "Desktop N" when Windows has no name), its own wallpaper when it is a picture set in Settings (videos/scenes show a plain card), and the icons of its apps (grouped by `GetWindowDesktopId`, a documented call). Click/Enter/number keys switch; Left/Right, PageUp/PageDown, wheel move; Esc closes. Opens from the Desktops widget card ("Desktops overview") and as a hot corner action. Named "Desktops overview" in the UI, not Workspaces. **Switching uses Win+Ctrl+Left/Right key presses on every build**, so no undocumented interface is used and nothing depends on the Windows build number (the job allowed guarded undocumented interfaces; I chose the fallback as the only path because it is safe and works on Windows 10 and 11). **Rename from the overlay is NOT built**: Windows has no public call and writing the registry name does not update a running Explorer reliably. Verified: build 0 warnings, tests for the step maths and the registry read, 1044 tests. NOT tested on screen with 2+ desktops (this PC has to be switched by hand). Manual: add two desktops (Win+Ctrl+D), open the overview from the Desktops widget, click the other card.

**12 Radial pie menu: built.** `RadialMenu.cs` + `Services/RadialMenuModel.cs` (+ 15 tests: clockwise hit test, ring positions, keep-on-screen incl. negative origin, token checking). Hotkey **Alt+Shift+R** (free; Alt+Shift+Space/E/D and Ctrl+Alt+arrows are taken), and a hot corner action "Radial menu". Up to 8 items: built-in actions (Quick Search, launcher, window overview, desktops overview, show desktop, lock), workspaces and pinned programs; edited in Settings > Dock features > Radial menu (8 slots). Choose by moving toward an item and clicking, or the number keys 1-8; Esc or a click outside closes. The overlay covers the display the pointer is on and keeps the ring on screen. Settings are untrusted: tokens are checked, programs must pass `ShortcutPolicy.Allowed` and be a full path; a program opens only if it is pinned (like a click on its dock icon). NOT built: a "Quick Search commands" item kind (the Quick Search action opens Quick Search itself). NOT tested on screen / multi-monitor / DPI 150%: needs a real session. Manual: press Alt+Shift+R, move toward an item, click; try it on a second display.

**6 Per-display docks: mostly existed; one gap closed.** The audit was right that extra displays have their own dock (`DockWindow`), and found more than expected: `MonitorDock` (`Preferences.MonitorDocks`) already keeps each display's own pins, edge, icon size and "pinned only", keyed by the stable display key (`Display.Key`, from the monitor's interface id), kept when a display is unplugged, and part of the settings file (so of backups). Added in 1.1.9: **per-display auto-hide** (menu "This display's dock" > "Hide this dock automatically"; `MonitorDock.AutoHide`, null = follows the main dock, so old files behave as before; 2 tests). Not changed: the full dock (main display) and the compact docks stay two different windows. NOT tested: a real second or third display, a docking station, reboot ordering (needs hardware); 1.1.8's scroll-to-cycle and drop-to-open on extra docks were not re-tested here.

**15 Smart Dock Profiles: built, with a limit.** `Models/DockProfiles.cs`, `Services/DockProfileLogic.cs` (+ 18 tests), `DockProfileHost`, `MainWindow.Profiles.cs`, Settings > Dock features > "Smart dock profiles". A profile = a named set of the dock's own pinned shortcuts (`DockSettings.Shortcuts`); pins imported from the Windows taskbar are shared by every profile because Windows owns them (limit, in the help text). Rules by display (stable key), Wi-Fi name or time range (may cross midnight), evaluated once a minute and only while on; first matching rule wins; a rule is shown as a sentence and the user confirms it before it is saved; switching saves the current shortcuts into the profile that was active first, so nothing is deleted (deleting a profile is its own button with a confirmation); a profile chosen by hand stays until a rule's answer changes. Off by default; in backups (it is in `feature-settings.json`); values from a file are cleaned when used (no command lines, shortcuts must pass `ShortcutPolicy`, limits 12 profiles / 24 rules). Wi-Fi name: read with the existing `RadioControls` (no location prompt of its own); if Windows hides it (Windows 11 24H2 asks for the Location permission) a message explains this once and Wi-Fi rules stay inactive. NOT tested on screen / with a real SSID or a second display.

**1 Liquid Glass lens: not started in this session** (see the summary: needs a shader + a capture of what is behind the dock + CPU/GPU measurement + an ADR).

### Phase 2 result

`v119-medium` merged into `release/1.1.9` (`98fe9cb`). Published portable `--check` on the merged tree: first run stopped in the copy-conflict check (`ClickDialogButton` threw `ArgumentException` from UI Automation while a native copy dialog was open; the job's own docs say two window checks can fail once if focus is stolen), second run `PASS all checks.` (2 expected SKIPs). Built: 6 (gap closed), 7 (without phone), 12, 13 (no rename), 15. Left out with reasons: 10, 20. Not started: 1 (Liquid Glass lens). Tests: 1076 pass.

### Decision 2026-12-16 (Abbas): Azkar are Quran only

The Sunni (Hisn al-Muslim set) and Shia (Tasbih of al-Zahra) azkar were removed. The Azkar widget now holds only the Tanzil Quran text (Ayat al-Kursi and the last three surahs as azkar, plus 8 verses). No hadith or other azkar. The Seen Arabic notice was taken out of THIRD_PARTY_NOTICES. Live scores (20) are dropped for good.

### Phase 3 (branch v119-large)

Threat model written first: `docs/THREAT_MODEL_1.1.9.md` (reviewed by hand in the interrogate style; the gstack/pstack skills were not run as agents here).

**2 Dockhaven MCP server: built.** `Services/Mcp/*`, Settings page, `--mcp` entry, `docs/MCP.md`, `docs/adr/0002-mcp-server.md`, SECURITY.md. 8 tools (5 read, 3 action), per-tool Off/Ask/Allow, notifications always ask, 60 s popup timeout = no, hand-written JSON-RPC, stdio bridge to a user-only pipe. 25 tests including a test client that sends requests through the real bridge and a real pipe. NOT built: a wallpaper tool (the wallpaper library has no id list API I could use safely) and a TCP transport. NOT tested: with real Claude Desktop / Claude Code (needs you; configs are in the docs and copy buttons in Settings).

**MCP fix (found by running the real exe).** `Dockhaven.exe --mcp` hung with no dock running: the bridge was waited on from the WPF UI thread while its awaits needed that thread. Now run off the UI thread; the real exe answers with the "not running" error (exit 1). Unit tests could not catch it because they have no UI thread.

**5 Ask AI about this window: built.** `Services/Ai/AskAi.cs`, `AskAiWindow.cs`, `SettingsWindow.AskAi.cs`, ADR `docs/adr/0004-ask-ai.md`. Alt+Shift+A, off by default. Own API key (https) or a local server (Ollama, http only for localhost). Key in a DPAPI file, not in settings or backups. The text is shown in full and editable; nothing is sent without Send; password boxes are skipped; private windows warned; answer is a read-only box. 30 tests (endpoint rules, request/answer parsing, wrong key, empty, timeout, no key, bad address, key encryption). Left out: the screenshot option and a dock-icon menu item (hotkey only). NOT tested: with a real key or Ollama, and on screen (needs you).

**3, 4, 18 Phone bridge, clipboard, Edge Beam: left out.** `docs/adr/0003-phone-bridge.md` compares the three options and says why none is built without a real Android phone to test pairing and encryption.

**14 Global menu bar: left out after a spike.** Checked the windows open on this PC: no window had a classic Win32 menu (GetMenu = 0 on all 10); only Notepad exposed a UI Automation MenuBar; Brave/Chromium, Electron (T3 Code), WhatsApp, Settings and the shell exposed none. A menu bar that works for one app in ten is a bad experience, and showing menus from other apps would need either invasive hooks (not allowed) or per-app UIA code. Not built, not shipped as experimental. Learnings are in `docs/wiki/global-menu-spike.md`. Office, VS Code and Explorer were not installed/open for the spike.

**1 Liquid Glass lens: not started** (needs a shader and GPU measurements; waiting for your decision).

### Final security pass (Phase 3)

See `docs/security-review-1.1.9.md`. Fixed: Ask AI key bound to its host; backup restore no longer carries `Mcp` or `AskAi` (decision: a user restoring their own 1.1.9 backup must switch MCP and Ask AI on again); MCP wrong-type messages; `--mcp` hang.

### Phase 4 (branch v119-lens)

**1 Liquid Glass lens: built.** `Services/GlassLens.cs`, `Assets/Shaders/Lens.hlsl/.ps`, `tools/compile_shader.ps1`, `SettingsWindow.Lens.cs`, ADR `docs/adr/0005-glass-lens.md`. Settings: Glass style Classic or Lens, four sliders (bending, colour split, edge highlight, blur), off by default. Reuses the live glass capture (dock excluded from capture); falls back to Classic with a message for high contrast, battery saver, Solid glass or a failed capture. 6 tests (veil contrast >= 4.5:1 over pure white, fallback rules, clamping, a real shader render checked pixel by pixel); a `--check` step renders live frames and measures CPU (about 18 percent of one core with the lens against about 14 percent classic on this busy PC). Seen: the rendered test picture and the live dock frame. NOT tested: Windows 10, other GPUs, a busy real wallpaper (the look needs your eye; `arena` was not run).

## After 1.1.9: Weblate prep (branch `weblate-prep`, not merged, 2026-12-20)

- Turkish and Arabic moved out of `UiText.cs` / `UiText.Arabic.cs` into `Assets/Lang/tr.json` and `ar.json`; English stays in code. `BuiltIn` is now English only. The 10 Arabic-only texts (`OK`, `Cancel`...) had no `Entries` key and were never shown; they are gone.
- Count texts are `Name_one` / `Name_other` (was `Name.one`) in code, `tools/en_keys.json`, every language file, `PluralRules` users, `check_lang.py` and `translate.py`. `BtKind_other` is now `BtKind_device`.
- `tools/en_keys.json` is the only English base and `Tests/EnglishKeysTests.cs` keeps it in step with the code. It had 33 stale texts (removed from every language file too), 35 inline `T()` texts missing and 11 `Entries` keys missing (added to every file with their English text).
- `FlowDirection` comes from the language's `Rtl` flag: **Hebrew now lays out right to left** (it did not before).
- A `T("English", ...)` text that is also an `Entries` key (`Close`, `Settings`, `Unpin`, `Left`, `Right`) now shows its Turkish text when the interface is Turkish (it showed English before).
- Not changed: the Arabic argument of inline `T("English", "Arabic")` calls still lives at the call site.
