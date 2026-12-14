# Dockhaven 1.1.6 release review (Opus 5.5 advisor)

Repo `Dockhaven UI Improvements`, branch release/1.1.6 at 8ed8a43, base 9773b89. I read the code. I did not build or run anything.

## Verdict: SHIP AFTER FIXES

The code is in good shape. The F03 handoff is careful: it checks the token, session and logon, checks the PID at both ends of the pipe, locks the setup file, verifies its hash and starts setup suspended. The IFileOperation path never repeats a partial operation through SHFileOperation. The glass and cat changes are contained. The release paperwork is not ready, and the two riskiest changes (F03 and Windows 10) have no real-world run yet.

## Blockers
1. **Scope is not recorded.** Plan "Plan amendments" (Dockhaven-Implementation-Plan.md:192) still says "None yet". 1.1.6 also ships items the plan schedules later: F19-F21 (glass and cat, 1.1.7), F22-F24 plus F32 (wallpaper library, 1.1.8 and deferred), all of F12 and all six F14 styles (1.1.7), and the F16 COM path. Plan line 387 says "Spike result: not run ... Fail branch shipped", but the code ships IFileOperation. release.yml no longer builds the Portable ZIP, while the plan checklist (line 655) and README line 20 still expect it. Fix: add one amendment row per item with the owner's approval, correct line 387, and record the decision to drop the ZIP (or put the ZIP back).
2. **The test report does not match the merged build.** docs/test-report-1.1.6.md:59-61 still says F12, the F16 spike and F06 are "Not part of 1.1.6". The last totals are 372 tests and 85-88 checks, but the brief claims 451 tests and 86-87 of about 88 checks. Fix: add a merged-build section with the real totals, the wallpaper crash fix and each open item marked Pass, Fail or Blocked.
3. **No clean desktop suite run on the merged build.** One of the failing checks, transparent-area click, covers code this release changed (LiveWallpaper click-through and the glass changes). "The old RC also fails" is a reasonable guess, not proof. Fix: rerun `--check` on the merged build with the PC idle (no game launcher) until it passes 88/88, or show that each failure is the environment.
4. **F03 is a Must item and has never run for real.** The plan gate (line 153) needs one real elevated update that ends with one restart as the standard user. Run the update test kit before tagging.
5. **Windows 10 has never been tested.** installer/Dockhaven.iss:28 now sets `MinVersion=10.0.19041` (1.1.5 had 22000). On an untested OS this app replaces the taskbar. Fix: smoke-test one real Windows 10 PC (install, dock, Recovery, Settings), or put 10.0.22000 back for 1.1.6.

## Should-fix
- **Services/DeElevatedLauncher.cs:268-274: a failed update after commit leaves no dock.** After "commit", the helper gives up if the old process takes more than 30 s to exit or the shell changes. The parent has already shut down, and App.xaml.cs:406-410 returns without restarting. The user is left with no dock and no message, but the plan (line 269) asks for recovery instructions. Smallest fix: on that path, start `Dockhaven.exe --restart` from the helper, which runs as the standard user.
- **All-users installs (new in this release) bring UAC into the background update.** InstallerArguments (DeElevatedLauncher.cs:304-306) passes `/ALLUSERS`, so the silent setup asks for UAC. If the user declines or is not an admin, Dockhaven has already exited and does not come back (same path as above). Fix: for AllUsers, only update when the user asks (no automatic install), or restart Dockhaven when setup exits with an error. Test both on the owner PC.
- **installer/Dockhaven.iss:25 can create a second install.** `PrivilegesRequiredOverridesAllowed=dialog` lets someone choose "all users" over an existing per-user 1.1.5 install. The result is two copies and two uninstall entries, and the Run key moves to the new copy. Fix: in InitializeSetup, refuse (or point to the existing install) when the other scope already has an InstallLocation. Also check that UsePreviousPrivileges picks the earlier mode by default.
- **Files/FileOperations.cs: the two paths disagree when every conflict is skipped.** On the COM path the result is Failed (test report line 102). On the SHFileOperation fallback it is Canceled. Make them the same (Canceled matches the user's choice).
- **README: the download links need updating.** The post-publication commit must drop or replace the Portable ZIP link, because no ZIP asset will exist.

## Notes
- **Services/LiveWallpaper.cs is sound.** The window stays click-through and attached above Progman, and Pause resets when the request changes. The old background is kept until the new one plays its first frame, and failures are not retried in a loop. Only the first surface is checked by `Attached` (line 83), so a second display that gets lifted waits for the main one to trigger PlaceAll. A Span window across monitors with different scaling is not handled (one window, one DPI). Both are acceptable for 1.1.6.
- **Wallpaper library:** saves go through a temp file and an unreadable file is kept as `.unreadable`. Removing an entry deletes only the thumbnail, never the video. The panel unsubscribes its static events on Unloaded. The crash fix (c98c3e2) is correct.
- **Files/FileOperationInterop.cs:** the GUIDs, method order and COPYENGINE codes match the SDK. The sink, the shell items and the operation are released in `finally`. Undo with `FOFX_ADDUNDORECORD` is still not verified.
- **Glass:** GlassQuality.Effective falls back to Solid for transparency off, high contrast and battery saver. ThemeManager raises MaterialsChanged, so the dock and top bar refresh. The Settings tint is now #15161A at a minimum of 0xCC (was #26262B at 0x66), Solid is forced on battery saver, and light-theme Glass Settings now uses #F7F8FA. These are the deviations stream B reported. Accept them in the amendment.
- **Cat:** it uses elapsed time and a timer interval it sets itself. It stops while locked, hidden or off, and shows a still pose when animation is off. There is no cat in high contrast. Its SessionSwitch and CatOptions subscriptions are released on Unloaded or when the kind changes.
- **USB watcher:** it registers off the UI thread, guards against restart races with a generation counter, and runs only while banners are on. The `MediaType='Removable Media'` match will also announce internal SD card readers.
- **The updater fixture is compiled only under `DOCKHAVEN_UPDATE_TEST`.** Confirm the release build does not define that symbol.

## Owner-only tests required before release
1. F03: an elevated automatic update between the two QA builds (current-user scope). Expect one setup run, one restart as the standard user and one notice. Repeat with an all-users install, including declining UAC.
2. Installer: a clean install, an upgrade over 1.1.5 that keeps settings, pins and startup, uninstall, Portable into an empty folder, and the new icons.
3. F04: right-click, drag selection and Shift+F10 on the desktop with live wallpaper on, then Pause and Resume.
4. F16: copy and move with a conflict (Skip and Replace), Cancel, a removed USB drive, and Undo in Explorer.
5. F15: a real USB flash drive (Open and Safely eject). If a headset or phone toast does not appear, drop that kind and record it.
6. Windows 10 smoke test (or revert MinVersion). Check high contrast, light and dark with glass set to Solid.
7. Wallpaper library on two displays, kept after a restart (it ships, so test it).

Touch input (F12) can stay open as a documented gap.
