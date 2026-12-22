# Dockhaven 1.2.0 release notes: The dock, reimagined

Built from `main` at 1.1.9 (tag v1.1.9). Branch `release/1.2.0`.

Lossless PNG recompression and removal of 17 unreachable Big Sur icons reduce the offline package while preserving the 27 Big Sur fallbacks. [Package measurements and manual checks](size-and-weight.md)

## Removed in the final batch (2026-12-22)

The built-in Files app, the Azkar and verse widget and the Plugins dock tile are gone; older text below that mentions them is history. Plugins remain as Quick Search rows. The Start menu's Power button has Log off, Sleep, Restart and Power off.

## Decisions for Abbas

1. 1.1.9 is already in `main` and tagged, so 1.2.0 starts from `main`.
2. Unanswered 1.1.9 decisions that touch this release: Azkar hadith sources (1.1.9 item 5), Restoring a backup removes the `Mcp` and `AskAi` settings (1.1.9 item 8). Neither blocks 1.2.0.
3. Fixed on the way: the test host hang. The test host's WPF Application belongs to a thread that no longer pumps messages, so `TransferList.Update` waited forever. The transfer list now takes its dispatcher from an injectable `DispatcherSource` (tests set it to none); production code is unchanged.
4. **Phase 1 was done only in part**, see `docs/perf-1.2.0.md`: azan re-encoded (-2 MB), the USB watcher no longer polls WMI, idle private memory 327 to 298 MB and CPU 1.67% to 1.02% (one run each, noisy). Not done: framework-dependent installer, language and font shrinking, shared clock and pausing on lock or display off, less blur/shadow, icon decode size, wallpaper suspend, EcoQoS. The USB scan after a device change is untested with real hardware (plug in a USB stick and a phone and see the toast).
4a. **After testing (Abbas):** the per-app speaker badge (feature 5) is removed completely; Start opens on all apps; recent apps get "Remove from recent apps". **Serious bug found and fixed:** `dotnet test`, `--check` and the perf probe wrote into the real `%LOCALAPPDATA%\Dockhaven` (setting the LOCALAPPDATA variable does not move it in .NET). That changed the dock's own settings during this work (recent apps and speaker badges turned on, Effects/Glass/Genie/prayer city/Alt-Tab style/auto-hide and widget order reset). Settings were restored from the pre-1.2.0 backup (`Dockhaven-backup-before-1.2.0`); the polluted copy is kept in `Dockhaven-polluted-by-tests-20261217`. Everything now uses `DOCKHAVEN_DATA`, with a test that fails if a test touches the real folder. The earlier perf numbers were taken on the real settings, so they are re-measured.
4c. **macOS icon packs are the default** (switch in Settings): the **GoldenGate** pack (pvzl, GPL-3.0; credit and full licence in `THIRD_PARTY_NOTICES.md` / `docs/GOLDENGATE-LICENSE.txt`) supplies 46 programs in 32, 48, 64, 128 px renditions, plus 256 px for 12 flagship apps, with `MacIconPack.Find(path, pixels)` picking the nearest size for the dock, Start menu, app grid, widgets and overlays; the older **Big Sur** pictures (27 icons from icon-icons.com's "macOS BigSur" collection) stay as the fallback for the 27 programs GoldenGate does not cover (Office, Teams, Adobe, browsers Edge/Yandex/VLC and others). Any other program's own icon is shown on a rounded light macOS-style tile (full-square icons are cut to the rounded shape), so the whole dock looks alike; both packs are switched by the same setting. **Big Sur licence not verified per icon** (noted in THIRD_PARTY_NOTICES.md): check before publishing; to drop it, delete `Assets/IconPacks/BigSur` and its `ByProgram` entries. GoldenGate is copyleft (GPL-3.0): check its redistribution obligations before shipping.
4b. **Phase 1 finished (L2, L3, L6, L7, L9)**, numbers in `docs/perf-1.2.0.md`. The big win: the live dock glass rebuilt its picture 8 times a second even when nothing behind the dock changed; it now keeps the picture until the screen under the dock, its size or its place changes. Idle GPU 4.16% to 0.35%, CPU 1.02% to 0.13%, cold start 3.1 s to 2.1 s. Also: background threads and scans run in EcoQoS and the whole program does while the session is locked, the display is off or the battery saver is on (Windows shows "Efficiency mode"); the memory saver and USB watcher start 10 s after launch; icon pictures are decoded at the size shown; the bundled fonts are subset (-0.5 MB) with a glyph-coverage test; Windows' own "Animation effects" off now stops the dock's animations too.
   **L2 (decided by Abbas: keep the old 69 MB offline setup).** **Update 2026-12-21: the framework-dependent setup and its runtime download were removed from `installer/Dockhaven.iss`; the setup is always the self-contained build (see the last section).** Before that, the 11 MB framework-dependent setup was the script's default when `/DSelfContained=1` was left out. It was: It ships the framework-dependent build and installs Microsoft's .NET 10 Desktop Runtime (about 60 MB, downloaded from Microsoft, signature checked, Windows asks for administrator approval) only when it is missing.  Tested here: the runtime check (found by the `shared\Microsoft.WindowsDesktop.App` folder, the way the .NET host does; this PC has no registry entry, which my first version relied on and so wrongly downloaded the runtime, now fixed), a real silent install over the old one, the download, the Microsoft signature check and the offline message (silent runs). NOT tested: the actual runtime setup with the Windows approval prompt, or a PC with no runtime (this PC has it; the test builds used a pretend-missing switch).
   **Not done, with the reason:** L3 satellite languages: setting `SatelliteResourceLanguages` to the languages Dockhaven ships keeps all 13 WPF ones, so there is no saving; dropping them would save 3.4 MB but turn WPF's own text-box right-click menu and similar texts English in those languages. Say if you want it. L3 gzip language files: only the active language file is ever read (they already sit compressed inside the single file), so nothing to gain. L5 shared clock: not done (idle CPU is already 0.13%, no measured gain). L6 shadows/blur: not replaced, idle GPU is now 0.35% so there is no number to justify it. L7 50-times open/close leak check: not written.
5. Recent apps (item 6) is built as an optional dock section: up to 3 closed programs, off by default. Left out: **Theme Studio** edits the nine colours of the 1.1.8 theme file only (no blur, corner radius or icon tint, because those are not in the file format); **voice** "search" opens Quick Search (a closed offline list cannot hear free words); the **speaker badge** reads audio sessions every 4 s while on (event-driven COM notifications not built); hidden tray icons keep clicks and right-click menus but Dockhaven's tray host does not show balloon tips at all (also true before); Dockhaven has no search over its own settings, so there is no "settings search entry".
6. The dock-click default "Shift+click opens a new window" and "middle-click opens a new window" are on by default (the plan's choice); everything else new is off.
7. **Stage mode** parks waiting windows at x = -24000 (like Windows does for minimised ones) so their thumbnails stay live; a recovery file (`stage-recovery.json`) puts them back after a crash. Elevated, full-screen and owned (dialog) windows are skipped with a note. Drag-to-group allows at most 3 windows on the stage. Not tested: 2 or 3 displays, mixed DPI, Windows 10.
8. **Voice control**: Windows' speech recognition may need "Online speech recognition" (Settings, Privacy and security, Speech) switched on even for the offline list; the app says so when it fails. Not tested with a real microphone here.
9. The lens glass check (`CheckLensGlass`) fails on the released 1.1.9 as well on this PC (no frames); I skipped it with `DOCKHAVEN_SKIP_LENS=1`. Cause not found.
10. Issues: 24 and 8 (Windows 10): the tester has not said which animation fails; nothing to reproduce. Please post: which animation, Windows animation effects on or off, battery saver or high contrast, VM or real PC, and the About diagnostic text. Issue 12: new controls have Automation names and keyboard access (tests pass); a real Narrator pass is on the manual sheet. Issue 14: choose-your-own azan added; no licensed recording can be found by code.
11. README translations were not regenerated (`docs/readme/source.md` has no version text). Screenshots of themes were not taken.
12. **Batch of 2026-12-20** (Abbas's list, see `docs/wiki/dock-extras-1-2-0.md`). Choices made without asking, change any of them:
    - Quick Search web keywords box deleted; the saved list is kept and `g`, `yt`, `w` still work.
    - Glass quality is always Full Glass (Solid only when transparency is off, high contrast or the battery saver).
    - GoldenGate masking is a clip to the pack's rounded shape; no tile behind (the older tile version is in git `fd36995`).
    - Recent songs (kept 30 days): Windows does not give the URL, so Spotify songs only open Spotify's search; a browser song plays by its video id when the card's list or an earlier click gave one, else the first YouTube result.
    - Lyric offsets live in `lyric-offsets.json`, not in settings, so a backup never carries song names.
    - Screenshots (changed 2026-12-21): the dock is no longer hidden from screen capture at all (no `WDA_EXCLUDEFROMCAPTURE`, no key hook). Screenshots, recordings and remote desktops such as RustDesk now show it; the live glass draws the desktop and the windows below the dock instead of copying the screen (changed 2026-12-22: a plain copy did contain the dock). The Print Screen / Win+Shift+S hook is gone.
    - Color "CSS" copy is `color: #rrggbb;`. Color picker, quiet mode and Standby shortcuts are off by default (Alt+Shift+C, Q, S).
    - Voice memo: rename and delete exist; delete goes to the Recycle Bin. A blocked microphone shows Windows' privacy page. Level uses Core Audio's peak meter.
    - Currency: your own rate means "1 USD = n CODE" and needs the bank's USD rate.
    - Quiet mode: "hide message text" applies to the banner and its Narrator name; the Notification Center list stays complete.
    - Standby: moving the mouse does not close it (the player buttons would be unreachable); a key, a click, the wheel, losing focus, lock, sleep or a display change close it. Night mode is 22:00-06:00.
    - Clock looks use the existing 12/24-hour and seconds settings; "shadow" for Neon means the glow.
    - Updates: automatic install is on by default and also for all-users installs; Windows' UAC prompt is the consent. The updater only works when the build gets `-p:UpdateRepository=tigrisloop/dockhaven`, and needs public releases there.
    - Edge docks (top, left, right): the Genie open/minimize pour was drawn for a bottom dock only; it now turns the window and tile into the bottom picture and back (`WindowEffects.GeniePoint`, tested for all four edges). The dock's own bounce, lift, magnify, marks and the effects layer sit inside the turned dock frame, so they already pointed away from the screen edge; per-edge shots are in the `shots` check.
    - Auto update: this PC's `settings.json` already has `AutoUpdate: true`, so nothing is migrated; a saved `false` stays `false` (the person's choice).

## Phase 0 audit

| # | Feature | Status | Builds on | Files | Plan |
|---|---|---|---|---|---|
| 1 | Stage mode | missing (DWM thumbnails exist only in the preview code) | Alt+Tab preview, NativeWindowTracker | Services/WindowThumbnailPreview.cs, Services/NativeWindowTracker.cs | new Services/StageMode.cs |
| 2 | Voice control | missing (no SpeechRecognition use) | none | new Services/VoiceControl.cs | list grammar from pinned + running apps |
| 3 | Theme Studio + 8 themes | partly (theme files, ThemeFile.cs, ThemeStyles.cs, ThemeManager.cs, gallery) | 1.1.8 theme files | SettingsWindow.AppearanceGallery.cs, SettingsWindow.ThemeFiles.cs | live editor + WCAG check |
| 4 | Tray icon manager | partly (TrayHost lists icons with Hidden flag, TrayWidget) | TrayHost | Services/TrayHost.cs, Widgets/TrayWidget.cs | rules keyed by GUID or path |
| 5 | Per-app mute | partly (AudioSessions has Muted and Playing) | AudioSessions | Services/Widgets/AudioSessions.cs, DockWindow.cs | speaker badge on dock icon |
| 6 | Dock layout kit | partly (indicators in DockWindow.cs, ThemeStyles.cs) | existing dock items | DockWindow.cs, DockSettings.cs | spacer item kind, indicator styles |
| 7 | Dock click actions | partly (middle-click handling in dock) | dock click code | DockWindow.Actions.cs | action map per modifier |
| 8 | Ramadan mode | partly (Hijri.cs has DaysUntil, Format; PrayerTimes) | Hijri, PrayerSchedule, NextPrayer | Services/Hijri.cs, Island | pure time maths + island row |


## Release log

The 1.2.0 branch includes Weblate's i18next JSON v4 layout. Turkish and Arabic now load from `tr.json` and `ar.json`. English stays in code and `tools/en_keys.json` supplies the translation catalog. See [Localization](wiki/localization.md) for the contributor workflow.

All features built on branches v120-quick (4, 5, 6, 7, 8), v120-medium work done directly on the same line (1, 2, 3) and v120-issues (14). Verified with unit tests (1224 pass), `check_lang.py` (0 problems), a published-build `--check` with isolated settings (PASS all checks; lens glass and wallpaper click-through skipped) including a real-window Stage mode check.

| Feature | Verified | Not verified |
|---|---|---|
| 8 Ramadan | time maths and settings tests | on screen on the island |
| 7 Click actions | rule tests | real clicks, single-instance note |
| 5 Per-app mute | classification tests | real audio session toggle |
| 4 Tray rules | rule tests | real tray icons |
| 6 Layout kit | marks/targets tests, app starts | how marks look; spacers on screen |
| 3 Theme Studio | state tests; all built-in themes pass the contrast check | window on screen |
| 2 Voice | grammar and matching tests | microphone and recogniser |
| 1 Stage | layout tests, real two-window check | multi-display, Windows 10 |
| 14 Azan file | validation tests | playback |

Manual test sheet for Abbas: turn each feature on in Settings and try it once (Stage with 3 windows and a second display; voice in English, Arabic and Turkish with a microphone; Theme Studio edits, save and reopen; spacers by dragging; speaker badge with a browser playing sound; Ramadan after setting the Hijri adjustment so Ramadan is today; azan file playback). Narrator pass over the new controls.

## Batch of 2026-12-20: what was checked

Commands run on release/1.2.0 (Windows 11, one display, 100%-scale checks drawn at 100% and 150%):

| Check | Result |
|---|---|
| `dotnet build -c Release` | 0 warnings, 0 errors |
| `dotnet test` (isolated data folder) | 1372 passed, 0 failed |
| `python tools/check_lang.py` | 0 problems (29 notes: optional plural variants only) |
| Published exe `--check` (isolated data folder, `DOCKHAVEN_SKIP_TRANSFERS=1`) | PASS all checks (84 PASS lines) |
| `DOCKHAVEN_CHECK_ONLY=appbars` | PASS: a normal maximized window stops at the bottom dock's strip (one display) |
| `DOCKHAVEN_CHECK_ONLY=clocklooks` | PASS: all 7 looks fit the tile in light and dark, 100% and 150%, sizes 80 and 120; PNGs looked at |
| `DOCKHAVEN_CHECK_ONLY=shots` | PASS; per-edge screen captures looked at: marks sit on the screen-edge side on the left, right and top dock |
| `--check-updater` | PASS |
| Installer | `Dockhaven-Setup-1.2.0.exe` (80 MB, self-contained, built with `-p:UpdateRepository=tigrisloop/dockhaven`), installed silently over the old 1.2.0, started; the installed exe matches the published one by SHA-256 |

Bugs the checks found in this batch's own code, fixed: the Standby entry used an icon that does not exist (it would have crashed the dock menu), the top bar did not hand its strip back when it closed (handle was gone), the island never showed the lyric line (song state was never set), the Genie only worked for a bottom dock.

Not verified: a second display (appbar strip per monitor, Standby on the chosen display); a real Bluetooth device (list, battery, pairing); a real microphone (.m4a, pause, level, blocked-microphone message); music playing (lyrics on the card and island, vinyl and cassette, recent-song click); Narrator; Windows 10; the update downloading from a real GitHub release (the repository needs public releases).
The native copy/move conflict-dialog check (`CheckFileTransfers`) timed out in 6 of 8 runs on this PC (focus-sensitive; the transfer code was not touched); `DOCKHAVEN_SKIP_TRANSFERS=1` skips it. The wallpaper click-through check is skipped as before.
Perf probe (`tools/perf-probe.ps1 -Compare`): the idle numbers swing a lot between runs on this PC (working set 105 to 157 MB for this build, 311 MB for the build before this batch; GPU average 0.28 to 0.87%); the publish folder is 85.4 MB, and the build before this batch was already 85.2 MB, so the budget file (2026-12-17) was stale: `portableDirMB` (now `publishDirMB`) raised 74 to 90 and `installerMB` 69 to 90 in `docs/baseline/budget.json` (the figures were measured self-contained; the batch itself added about 0.2 MB).
The Start and App grid tiles showed a stray grey pill on top, left and right docks (the template's mark bindings had no fallback, so they defaulted to visible): fixed with `FallbackValue=Collapsed` in `Design/Theme.xaml`, confirmed in the per-edge screen shots. The new `newui` check (`DOCKHAVEN_CHECK_ONLY=newui`) builds the cards no other check opens and found a real crash in Standby (closing a window that is already closing): fixed.

Manual sheet: right-click the dock, Standby; Control Center, Quiet mode and Bluetooth; play a song with lyrics on and off; open Settings, clock looks; record a memo; set a cup goal; add IQD as your own rate; pick a color; change the dock edge to top/left/right and open and minimize a window (Genie).

## Lyrics follow-up (2026-12-21)

LRCLIB client (own User-Agent, one request at a time, Retry-After plus jitter, 404 = no lyrics for 24 h, instrumental), 50 MB disk cache with a Clear button, YouTube title cleanup, one consent question for the card and Settings (album and length are named in the text), parser that never throws, offset buttons that match their labels, local `.lrc` also checks the artist, recent songs by player, desktop widget and island release their timers and handlers. Checked by unit tests only (fake HTTP handler, no real LRCLIB): title cleanup (25 titles, English and Arabic), duration match, 404/429/503/non-JSON/instrumental, cache hit and expiry, Retry-After blocking a second song, lyrics off cancelling a lookup, parser overflow, offsets store, lyric clock, backup keeps this PC's lyrics choices. NOT checked: Spotify, Chrome/YouTube, a desktop player, the Settings button, the consent dialog on screen; steps in `docs/lyrics-notes.md`.
## Fixes batch of 2026-12-21: security and rules (branch of the review follow-up)

Done, with the finding id: recent apps and every launch of a pinned or recent program go through `ShortcutPolicy.Allowed`, before the file is probed (S-01, S-13); a declined administrator prompt for an automatic update is remembered per version (S-02, F4); one `ShortcutPolicy.IsNetworkPath` for `\\host`, `//host`, `\/host`, `\\?\` used by the voice-memo folder, the azan file and the notification logo, and a restored backup clears the recordings folder and the calendar link (S-05, R05, S-11); the backup now scrubs all four files (S-06, R12, F8); hiding the voice-memo widget while the microphone starts stops the recording as soon as it is on (S-09, R06, R-13); compact and full docks use one `QuietMode.Plan` (S-10, R02, F5); the missing `Off` key (R08); `Desk.L` and `T()` menu texts moved to UiText keys (R10); README, CHANGELOG, wiki, ARCHITECTURE, test report and security review corrected for removed features and wrong defaults (R03, R04, F19); `tools/release-gate.ps1`, `perf-probe.ps1`, the appbar check, the data-folder guard test and the size budget (F1, F2, F3, F6, F11, F12, F14); own-rate USD, drink-count validation and tests (F15, F16, F8, F10); `Checks.NewUi` and the effects test can fail on what they name (F17).

Decisions for Abbas:
- **Updates (S-03).** The SHA-256 comes from the same GitHub release as the installer and the installer is unsigned, so it is an integrity check, not a publisher check. I did NOT add a signature check: a check that has to let unsigned files through adds nothing against a hijacked release, and one that refuses them would block every update today. `SECURITY.md`, the README and the wiki now say this plainly. **Decision (2026-12-21): `AutoUpdate` stays ON by default, as the owner asked (automatic install of the latest release for all users).** The risk is documented: whoever can publish to the GitHub release can reach every auto-updating PC until the installer is signed. A declined administrator prompt is remembered per version. Switch off in About or App options.
- **Keyboard hook (S-12, P5).** Resolved 2026-12-21 by removing it: the dock is no longer hidden from screen capture, so there is no Print Screen / Win+Shift+S hook any more.
- **Behaviour change:** a pin or recent app that points to a script (`.bat`, `.ps1`...) or a network path (`\\host`, `//host`) now refuses to start ("Dockhaven cannot start this app (security rule)"), because `OpenDockApp` checks `ShortcutPolicy.Allowed`. Normal programs are unaffected.
- **Recent apps, click-action choices, dua text.** The settings rows are gone, so the docs now say so (the code is dormant: nothing switches recent apps on). Say if you want the rows back instead.
- **Fireworks** drew nothing on a dock narrower than 120 px. Fixed on 2026-12-22 with the new effect engine: every one of the 30 kinds draws on left and right docks, and there things fall down, not sideways.

What was checked (2026-12-21, in a worktree, isolated data folder, the app was not run): `dotnet build -c Release` 0 warnings, 0 errors; `dotnet test` 1430 passed (new: `Tests/FixesSecurityTests.cs`, plus changed `TestDataFolder`, `DockEffects`, `VoiceRecorder`, `TransferProgress` tests); `python tools/check_lang.py` 0 problems (it does not see the new keys, see below).
Not checked: `release-gate.ps1`, the `--check` modes, the perf probe and the installer were changed but NOT run (running them opens windows); the gate script was only parsed with the PowerShell parser. The hook and the voice-memo race have no automated test beyond the pure decision functions. The new data-folder guard is skipped while a dock runs, and setting `Environment.ExitCode` in its ProcessExit handler is NOT verified to change the verdict of `dotnet test`. Nothing was tested with a real UAC prompt, microphone or second display.

Translations: new and previously unlisted keys are in `tools/pending-strings/fixes-security.json` (tr, en, ar). Seven of them (`Widget_shutdown`, `WidgetDescription_shutdown`, `CcCast`, `CcProject`, `CcBluetoothDevices`, `CcBluetoothLoading`, `ClockLocalTime`) already exist in `UiText.cs` and `UiText.Arabic.cs` but not in `tools/en_keys.json`; `add_strings.py` skips a key it finds in UiText, so those seven need adding to `en_keys.json` by hand (or by the new layout), then `translate.py --missing`. Nine are new (`MenuCat*`, `WidgetPlacementAbove/Below`, `DeskResize`, `MemoFilePrefix`); until they are applied the dock menu headings show the key text. `MemoFilePrefix` changes new recording file names to the interface language ("Recording 2026-12-21 ...").
## Reliability fixes after the 2026-12-21 review (agent fixes-reliability)

Checked by static reading plus `dotnet build -c Release` (0 warnings) and `dotnet test` (isolated data folder, 1419 passed, run 8 times; the new texts `ColorsSelected` and `StudioColourBad` wait in `tools/pending-strings/fixes-reliability.json`). The app, `--check` and the installer were NOT run.

- Crashes fixed: currency card (buttons reused across rebuilds; the real stack traces were in `app.log`), cassette look (tape packs reused), vinyl look (decimal-comma regions), Standby display pick (a struct never null), Standby close guard, Standby leaks after close (media manager handler, lyric timer), null entries in `stage-recovery.json`.
- Appbar: the full dock now reserves its own strip (not while auto-hide is on or the taskbar mode runs); re-registration after sleep removes first; owners follow a strip Windows moved; the listeners exist only while a strip is held. `--check` (`DOCKHAVEN_CHECK_ONLY=appbars`) now covers the full dock on all four edges and FAILS when nothing is reserved. Not verified on a second display, with a taskbar on the same edge, or at 150% scale.
- USB watcher: the window was message-only and never got the device broadcast; it is now a hidden top-level window (a test proves it is a top-level window). Still not tested with real hardware.
- One full-screen helper (`FullScreen.AppInFront`, Windows' own answer): a maximized window no longer counts. Manual Standby also refuses to open over a full-screen app.
- Desktops (no battery) count as on mains for auto-Standby and keep-awake.
- Not done: R-20 and P7 (Flip face bitmaps), P5 (the keyboard hook thread; security agent's S-12 overlaps), R-12 for the lyric part. (Since 2026-12-22 a manual Standby that is refused over a full-screen app says so.)
## Installer only and a new Setup wizard (2026-12-21)

What changed (branch worktree-wf_2f4005c0-7d2-4, installer area):
- One download. The `WindowsPortable` and `WindowsLightweight` publish profiles are gone; `WindowsInstaller` publishes the self-contained single file the setup carries. The setup has no .NET runtime step any more (that branch of `Dockhaven.iss` was the only user of the framework-dependent build; the updater, release workflow, README and winget only ever used the setup). `ReleaseUpdate.CheckAsync` lost its `installed` flag and always takes `Dockhaven-Setup-<version>.exe`. A copy that was not installed with Setup shows "Not installed" in About; the "(choose Portable)" link text is now "Get the latest Dockhaven Setup" (new strings in `tools/pending-strings/installer.json`; `AboutPortable` can be deleted from UiText).
- Wizard: `WizardStyle=modern dynamic` (Inno Setup 6.6+, here 6.7.1; `release.yml` now runs `choco upgrade innosetup`), new light and dark Harbor D art as PNG, 26 languages (Arabic right to left, the rest of the app's languages that Inno ships; others fall back to English), `ShowLanguageDialog=auto`, welcome and finish texts for en, tr, ar, task names through `[CustomMessages]`, version resource and URLs, desktop icon and start-with-Windows tasks as before, licence page from LICENSE.
- Uninstall asks "Also delete your Dockhaven settings and data?" (default No, silent never deletes, skipped when another account is signed in).
- Gate: the installer step runs right after publish and no longer depends on the dock being closed; `portableDirMB` is `publishDirMB` in `docs/baseline/budget.json`, `lightweightDirMB` is removed.

What was checked (no setup was started, no window opened):
| Check | Result |
|---|---|
| `dotnet build -c Release` | 0 warnings, 0 errors |
| `dotnet test` (update, startup and new `ReleaseAssetTests`) | 98 passed |
| `dotnet publish -p:PublishProfile=WindowsInstaller` | Dockhaven.exe 89,494,000 bytes + Recovery 40,960 |
| `ISCC /DAppVersion=1.2.0 /DSourceDir=... /DOutDir=... installer\Dockhaven.iss` | compiles, no warning; setup 84.9 MB (the earlier 1.2.0 setup was 84.3 MB: PNG art and 26 language files) |
| The same script with a QA `/DDockhavenAppId` and a dummy payload | compiles |

Not verified (manual sheet for Abbas): run the setup in light mode and in dark mode (Settings, Personalization, Colors) and look at every page: language dialog (set Windows to a language the setup lacks, e.g. Greek), welcome, licence, folder, tasks, ready, progress, finish; the all-users choice at the start (UAC); a silent install `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART`; an update from 1.1.9 (settings kept, startup choice kept); the in-app update path (needs a real release); uninstall with Yes and with No on the data question, once while Dockhaven is still running (the settings folder may be recreated by the running app), and `/VERYSILENT` uninstall (keeps the settings); Windows 10 for the wizard's dark mode; the Arabic wizard (right to left). Windows may offer to close Dockhaven during setup (`CloseApplications`), as before.

Window animations (2026-12-22): 20 open and close styles. Checked by tests (all styles, four edges, ordinary and maximized window) and off-screen renders of the real mesh; not run live. Manual sheet: pick a few new styles, then minimize, restore and close a window with the dock on the bottom and on a side.
## Start, All apps and Notifications icons (2026-12-22)

Drawn GoldenGate style icons (the pack has no bell and no launcher grid) with a light and a dark version, and a picker per button in Settings: candidates, all pack icons, own picture, reset. Saved in `CustomIcons` under `dockhaven:` keys; a restored backup drops icons on a network share (app icons too). Checked by off-screen renders and tests; the running app, and so the live change on each dock edge, was not looked at.
## World clock and flip clock (2026-12-22)
- Flip clock shows 08:55 instead of an empty first card; the spoken time is unchanged.
- World clock: search by city, region or country, online fallback (Open-Meteo), reorder and remove, same editor in Settings. Real names and names without signs both match ("Köln", "koln", "Saint Denis"). 17 time zones that Windows does not know or still has on old rules (Vancouver, Almaty, Casablanca...) are corrected inside the app. Not verified: clicking through the card and dialogs on the running app (checked with off-screen renders; the online search was tried for real, Arabic input included). Known limits: Havana is one hour behind until 14 March 2027 (Windows has the old rule); old names such as "Kiev" and two-character Chinese or Japanese names are not found.

## Velopack

The three Velopack phase branches were integrated locally. The build keeps the 1.2.0 version number. The [Velopack notes](velopack-notes.md) cover design decisions and VM checks. The [test report](test-report-1.2.0.md#passing-release-gate) records the passing full release gate, installer checks and remaining manual cases.
