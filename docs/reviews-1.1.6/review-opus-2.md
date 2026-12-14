# Dockhaven 1.1.6 round 2 review (Opus 5.5 advisor)
Branch release/1.1.6 at a6392aa, reviewed 8ed8a43..HEAD without Assets/Lang. I read the code only. I did not build, run or edit anything.

## Verdict: SHIP AFTER FIXES
The fixes are real and mostly well built. The update handoff is now sounder than in round 1: setup is started, and UAC answered, before the dock closes, and a failure after shutdown reopens Dockhaven. But that flow, and the installer's Pascal code, were rewritten again and have never run end to end. Release depends on the owner tests below.

## Round-1 items
- B1 install scope (Astra): FIXED. Dockhaven.iss:198-201 reads only HKA. InstallDefaultDir('') also uses HKA when the user goes Back from Portable (:411). PrepareToInstall (:343+) refuses the other scope's folder after resolving junctions, and a forced second copy asks first, with No as the default. UsePreviousPrivileges=yes (:39).
- B2 update recovery (both): FIXED in code, NOT TESTED. DeElevatedLauncher.cs:286-352: if UAC is declined or setup fails before Ready, the dock never closes. If anything fails after commit, RecoverUpdate (:360) runs --restart and shows a message. Startup and taskbar tasks are skipped when another admin's credentials elevate setup (UsePerUserTasks, iss:306).
- B3 prayer crash: FIXED. Preferences.cs:98-100, PrayerSchedule KeyPart null-safe, and the startup check is wrapped (PrayerReminder.cs:42).
- B4 Explorer Undo: FIXED for this PC. --check-explorer-undo passed for COM and Classic, and TransferEngine=Classic is the fallback. Still check on a normal desktop.
- Opus blocker 1 (scope not recorded): PARTLY. Amendments are recorded (plan:194-198). But plan:9 (status), :393 ("Undo not yet proven") and :661 (Portable ZIP pair) are stale, and the plan file is untracked in git.
- Opus blocker 2 (test report): FIXED (report merged-build section).
- Opus blocker 3 (quiet-PC desktop suite 88/88): NOT FIXED. It is still 86-87 of 88.
- Opus blocker 4 (real F03 run): NOT FIXED, and now more important because the flow changed again.
- Opus blocker 5 (Windows 10): PARTLY. The owner accepted it, and it is labelled "under testing" (plan:197). It is still not run on a real PC.
- Second-copy installs (Opus should-fix): FIXED. COM and Classic still disagree when every conflict is skipped (Failed vs Canceled). This is a documented Note.
- Astra should-fixes (registry per hive, file worker failure boundary, wallpaper id, null, rollback and layout, rotation off the UI thread, identical monitors, weather time, USB toast, glass Solid, cat Seen set): FIXED in code (ReleaseUpdate.cs:35-58, FileOperations.cs:52-76, WallpaperLibrary.cs:178-204, LiveWallpaper.cs:178-195/374-406, DisplayIdentity.cs:42, MetNorwayClient ParseTime, DockWindow WantsFrost, CatOptions Forget). The two-display, video and multi-partition paths are untested.

## New defects from the fixes
Should-fix:
1. installer/Dockhaven.iss:101 `'...\Uninstall\{{#DockhavenAppId}}_is1'`. The AppId line (:25) is proven fine: this PC's uninstall key is `{6B7D...}_is1`. This line is not. If ISPP keeps `{{` literally, ExistingInstallLocation and OtherInstallLocation never match. Upgrades into a custom folder would then default to a new folder, startup state would not be preserved, and the scope and Portable guards would do nothing. Check: `ISCC /E installer\Dockhaven.iss | findstr _is1` (or the IDE's preprocessed output). Smallest fix if wrong: `'...\Uninstall\{' + '{#DockhavenAppId}' + '}_is1'`.
2. Services/DeElevatedLauncher.cs:84-91. Every update check copies the 78 MB Dockhaven.exe to %LOCALAPPDATA%\Dockhaven\updates, including the silent scheduled checks on non-elevated PCs, which before only made an HTTP call. Defender scans each fresh copy, and that counts against the 30 s pipe and offer timeouts (:28, :158). Fix: skip the copy when the existing helper has the same size and timestamp, or check the version in-process and copy only after the user approves.
3. Timeouts do not line up. Setup waits only 45 s after Ready (iss:329, 450 x 100 ms). The helper allows the dock to close in an open-ended time after Ready, plus 30 s for the process to exit (:314). A slow shutdown (taskbar restore, video teardown) makes setup quit, so the old version reopens with an "update failed" box. Fix: raise the iss loop to about 3 min (1800).
4. (Minor, unlikely: no restartreplace files, and /NOCLOSEAPPLICATIONS is passed.) :292 /RESTARTEXITCODE=3010, then ShouldRecoverUpdate (:357) treats any code other than 0 as failure. Exit 3010 means success with a reboot pending. If it happens, setup's [Run] --restart and RecoverUpdate both start Dockhaven, and the box wrongly says the update failed. Fix: treat 3010 as success.
5. Leftover files. After a successful update the staged setup (updates\standard-user\Dockhaven-Setup.exe, about 72 MB) and the helper copy are never deleted. The 1.1.5 flow also left updates\Dockhaven-Setup.exe (it is on this PC). Fix: the new dock deletes them on its first start after the update (the marker logic already runs then).
6. Preferences.cs:78 and docs/test-report "an unknown value falls back to Auto". That is true only for numbers. A misspelled "TransferEngine": "Clasic" throws JsonException. Read() then returns defaults, and the next save overwrites every setting and pin. The report tells users to edit this key by hand. Fix: use a tolerant enum converter for this property, or correct the instruction and keep a copy of the bad file before overwriting it.
7. Stale plan lines: plan:9, :393, :661 and README:20 (ZIP link). Commit the plan file.
8. Round-1 should-fix "all-users plus background update" is only PARTLY fixed. The dock no longer dies, but App.Updates.cs:105-124 still runs a background check with AutoUpdate on straight into PrepareAsync. So on an all-users install, a timer downloads about 72 MB again and pops UAC with no user action behind it. A decline is logged silently (the error is gated on !background), so the next check repeats it. A standard user with no admin password gets this on every check. AutoUpdate is off by default (Preferences.cs:30), so this is a should-fix, not a blocker. Fix: for AllUsers, background checks only announce the update, or remember the declined version.
9. Dockhaven.iss:116-175 (ProcessUserSid). The P/Invoke code is untested: TTokenUser.Sid is a Cardinal, which is right only while Setup stays 32-bit, and lstrcpynW writes into a String buffer. If either fails, both SIDs come back empty. CanUseSignedInProfile is then False on every normal install, the Startup and Replace-taskbar tasks disappear, and the "cannot verify" box appears. This is covered by the installer owner test below.

Notes:
- LiveWallpaper.cs:178. `_failed` lasts as long as the app runs, so one temporary failure (file locked mid-copy, GPU reset) removes a video until restart. Acceptable, but say so in the walkthrough.
- LiveWallpaper.cs:185-190. If a new layout never shows a frame and never fails, both layouts keep decoding. Confirm a pending surface has a timeout.
- DisplayIdentity.cs:42. Identical monitors that have no device path now get no per-display wallpaper at all. This is safe, but it is a behaviour change.
- Dockhaven.iss:458-459. If an all-users copy is uninstalled with another admin's credentials, the user's Run value is left in place (a dead startup entry).
- PCs that block programs in %LOCALAPPDATA% (AppLocker or WDAC) can no longer update at all. The dock stays up, which is safe.
- The handoff is backward compatible. 1.1.5 starts the new setup without /DOCKHAVENHANDOFF, so the wait is skipped (iss:~378).

## Blockers before tagging
1. F03 real run on the final build, all four ways: per-user non-elevated automatic, per-user from an elevated dock, all-users with UAC accepted, all-users with UAC declined (then wait for the next scheduled check). In each case expect one setup, one standard-user restart, the right notice, and the dock back after a decline. Also run the 1.1.5 to 1.1.6 upgrade through the old updater.
2. A desktop suite run on an idle PC with 88/88, or each failure shown to be the environment.
3. Fix or disprove should-fix 1 (one ISCC /E command), and raise the setup timeout (should-fix 3). Both are cheap, and both decide whether F03 works in the field.

## Owner-only tests still required
F03 as above; Windows 10 smoke test (install, dock, Recovery, Settings) unless Abbas explicitly ships it untested; clean install, upgrade over 1.1.5 keeping settings, pins and startup, uninstall, and Portable into an empty folder. Pass/fail for the installer: on a plain per-user install the Startup task is visible, no "cannot verify" box appears, and the HKCU Run value survives the upgrade (this also catches should-fix 1 and 9); real USB flash drive and a multi-partition drive; two physical displays with real playback, layout switching and a corrupt playlist item; Explorer Undo on a normal desktop; light, dark and high contrast with Solid glass. Touch hold (F12) can stay a documented gap.
