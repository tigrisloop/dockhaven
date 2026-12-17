# Dockhaven 1.2.0 release notes: The dock, reimagined

Built from `main` at 1.1.9 (tag v1.1.9). Branch `release/1.2.0`.

## Decisions for Abbas

1. 1.1.9 is already in `main` and tagged, so 1.2.0 starts from `main`.
2. Unanswered 1.1.9 decisions that touch this release: Azkar hadith sources (1.1.9 item 5), Restoring a backup removes the `Mcp` and `AskAi` settings (1.1.9 item 8). Neither blocks 1.2.0.
3. Fixed on the way: the test host hang. The test host's WPF Application belongs to a thread that no longer pumps messages, so `TransferList.Update` waited forever. The transfer list now takes its dispatcher from an injectable `DispatcherSource` (tests set it to none); production code is unchanged.
4. **Phase 1 was done only in part**, see `docs/perf-1.2.0.md`: azan re-encoded (-2 MB), the USB watcher no longer polls WMI, idle private memory 327 to 298 MB and CPU 1.67% to 1.02% (one run each, noisy). Not done: framework-dependent installer, language and font shrinking, shared clock and pausing on lock or display off, less blur/shadow, icon decode size, wallpaper suspend, EcoQoS. The USB scan after a device change is untested with real hardware (plug in a USB stick and a phone and see the toast).
5. Recent apps (item 6) is built as an optional dock section: up to 3 closed programs, off by default. Left out: **Theme Studio** edits the nine colours of the 1.1.8 theme file only (no blur, corner radius or icon tint, because those are not in the file format); **voice** "search" opens Quick Search (a closed offline list cannot hear free words); the **speaker badge** reads audio sessions every 4 s while on (event-driven COM notifications not built); hidden tray icons keep clicks and right-click menus but Dockhaven's tray host does not show balloon tips at all (also true before); Dockhaven has no search over its own settings, so there is no "settings search entry".
6. The dock-click default "Shift+click opens a new window" and "middle-click opens a new window" are on by default (the plan's choice); everything else new is off.
7. **Stage mode** parks waiting windows at x = -24000 (like Windows does for minimised ones) so their thumbnails stay live; a recovery file (`stage-recovery.json`) puts them back after a crash. Elevated, full-screen and owned (dialog) windows are skipped with a note. Drag-to-group allows at most 3 windows on the stage. Not tested: 2 or 3 displays, mixed DPI, Windows 10.
8. **Voice control**: Windows' speech recognition may need "Online speech recognition" (Settings, Privacy and security, Speech) switched on even for the offline list; the app says so when it fails. Not tested with a real microphone here.
9. The lens glass check (`CheckLensGlass`) fails on the released 1.1.9 as well on this PC (no frames); I skipped it with `DOCKHAVEN_SKIP_LENS=1`. Cause not found.
10. Issues: 24 and 8 (Windows 10): the tester has not said which animation fails; nothing to reproduce. Please post: which animation, Windows animation effects on or off, battery saver or high contrast, VM or real PC, and the About diagnostic text. Issue 12: new controls have Automation names and keyboard access (tests pass); a real Narrator pass is on the manual sheet. Issue 14: choose-your-own azan added; no licensed recording can be found by code.
11. README translations were not regenerated (`docs/readme/source.md` has no version text). Screenshots of themes were not taken.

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
