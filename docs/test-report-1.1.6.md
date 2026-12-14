# Dockhaven 1.1.6 test report

Implementation is in progress. The installed baseline is 1.1.5 at commit `9773b89`.

## Baseline on the test PC

Windows 11 Pro build 26200, 16 logical processors, plugged into AC power. The desktop suite reported one active 3440 × 1440 display at 200% scaling. Windows reported 240 Hz on the active display adapter.

| Build | Check | Expected | Observed | Result |
|---|---|---|---|---|
| 1.1.5 | Installed executable with `--check-updater` | Asset selection, digest checks and corrupt-download rejection | Updater self-check passed | Pass |
| 1.1.5 | Installed executable with `--check` and its isolated settings | Core desktop workflows on the active display | Desktop suite reached `PASS all checks.` | Pass |
| 1.1.5 | Elevated Alt+Tab | Can switch to and from a real elevated window | The suite needed a second external window and skipped this case | Blocked |
| 1.1.5 | MET Norway backup weather | Sensible report with hourly and daily data | 14.6 °C, seven hourly values and seven daily values in the existing test | Pass |
| 1.1.5 | Open-Meteo request used by WeatherService for Amarah | Report for the expected time zone | Asia/Baghdad, 13.7 °C, 168 hourly and seven daily values | Pass for provider request |
| 1.1.5 | First resource sampler run with current desktop settings | Timestamped CPU, memory, handle and GPU readings | Four rows over 11.6 seconds. Dockhaven averaged 2.4% of one logical core. Final readings were 39.2 MiB working set, 721.7 MiB private memory and 1,591 handles. The current setup uses snow effects. | Pass for sampler |

The desktop suite’s 10-second idle probe reported 45.31% of one logical core and 24 ms for its latency probe. These short readings describe different workloads. The controlled ten-minute run and repeat measurements remain open.

The preference files and Windows startup entries were copied to a local backup before testing. The existing 1.1.5 installation is available for comparison.

## Phase A candidate

The first integrated 1.1.6 build passed 282 Release unit tests and the Windows desktop suite. The language checker found zero problems in 37 files. The ten-second desktop probe reported 22.03% of one logical core and 24 ms for its latency probe. Repeat the measurement under controlled settings before attributing the difference to code.

The early candidate built as a self-contained portable folder with Recovery and compiled with Inno Setup. The packaged 1.1.6 updater check passed, and a bad helper invocation exited with an error while installed 1.1.5 stayed running. A separate build with the local update fixture also compiled.

| Item | Required evidence | Status |
|---|---|---|
| F01–F02 performance and stability | Controlled baseline, repeatable defects, comparison after fixes and the final stability run | Baseline started |
| F03 elevated updates | Standard-user handoff and one real upgrade between isolated test builds | Automated checks passed on the early candidate. A real elevated update between the two QA builds remains open. |
| F04 wallpaper and desktop input | Pause survives settings refresh, Resume reattaches the video, and real desktop input works after Pause | Candidate window lifecycle check passed. Manual input checks and diagnosis remain open. |
| F05 prayer refresh | Unit checks and offline/reconnect verification on the desktop | Unit and existing prayer smoke checks passed. A real offline-to-online transition remains open. |
| F06 weather | Reproduce a specific symptom or record the workflows checked | Backup provider smoke check and primary provider request passed. Offline recovery and the reported symptom still need evidence. |
| F07 top apps | Sampling tests and CPU/RAM comparison with Task Manager | Sampling tests passed. The Task Manager comparison remains open. |

## Release candidate 1.1.6

Built from branch `release/1.1.6` on 2026-12-13 as an installer (`Dockhaven-Setup-1.1.6.exe`, 72.7 MB) and a portable folder (`Dockhaven.exe`, `Dockhaven Recovery.exe`) in `%LOCALAPPDATA%\Dockhaven\1.1.6-release-candidate`.

| Check | Result |
|---|---|
| `dotnet test Tests/Dockhaven.Tests.csproj` | 314 passed, 0 failed (three runs in a row). One earlier run failed `HijriTests.NextOccasionSaysWhichAndWhen` because three test classes changed the language setting at the same time. They now run one after another. |
| `tools/check_lang.py` | 37 language files, 0 problems |
| Published portable `--check-updater` | Pass |
| Published portable `--check` (desktop suite) | 85 PASS and `PASS all checks.`, including the new USB toast, clock width and Files copy/move checks |
| Idle reading of the portable build | 1.25% of one core, 375.5 MiB working set. Not compared with the 1.1.5 baseline yet: both numbers move with what else the PC is doing. |

Four desktop-suite runs of the development build failed in different places (Task Manager Alt+Tab twice, Quick Search once, one mid-run exit). The next two runs of the same binary, and the run of the published portable build, all passed. The suite drives real windows and depends on keyboard focus, so a run is only valid while the PC is left alone. No failure pointed at the new code.

### Not tested yet (needs a person at the PC)

- Elevated first upgrade and the unattended upgrade that follows, with a private test release feed (F03).
- USB toast with a real flash drive, a multi-partition drive, a phone and a headset (F15). The headset class (`MEDIA`) has never been seen on a real device.
- Installer: clean install, upgrade over 1.1.5, uninstall, and the new icons after Windows refreshes its icon cache.
- Right-click on the desktop with live wallpaper (F04) and copy or move with a conflict, cancel and a removed drive (F16).
- Light, dark and high-contrast themes and mixed display scales for the new About panel, clock styles and toast.

### Not part of 1.1.6

The vector (SVG) redraw of the icon (Inkscape is not installed; the icons were rendered from the approved artwork with `tools/make_harbor_icons.py`), F17 and F18, F25 and the resolution picker (MotionBGS approval), F08. F12, F14, F16 (`IFileOperation`), F06 and F19 to F24 and F32 were added later in the release; see the sections below.

## Final review round (2026-12-13)

Plan cross-check (Sonnet subagent), size advice (Opus advisor) and a three-pass code review of the whole branch (`cnp-scan-pr`, three Sonnet subagents; 54 candidates, 37 findings). 26 findings were fixed and re-tested. The 11 that remain are low-risk and listed in `.cnp/runs/2026-12-13T18-39-39-038Z-a498b7/findings.json` as needs-validation (accepted plan rules, cosmetic cases, or behavior by design).

Most important fixes: phone and headset USB toasts could never fire; the prayer tile went blank from Isha to midnight; the clock style stopped updating after a hide and show; the portable About link pointed at a file that is no longer published; a manual update waited for the download before saying a copy was running; a skipped file conflict was reported as Done.

| Check | Result |
|---|---|
| Unit tests | 319 passed |
| Language files | 37, 0 problems |
| Published portable `--check-updater` | Pass |
| Published portable `--check` | 85 PASS, `PASS all checks.` |
| Single setup file, silent `/PORTABLE=1` into a temp folder | Copied only `Dockhaven.exe`, `Dockhaven Recovery.exe`, `LICENSE`, `THIRD_PARTY_NOTICES.md`. No uninstaller, no registry change, startup entry unchanged. |
| Single setup file, Install edition | Compiles. Not run on this PC: it would replace the installed copy and its registration. |

Size: the installer is 72.7 MB and `Dockhaven.exe` 78.2 MB. Dropping the framework's translated folders saved 3.4 MB but also removed built-in WPF text in other languages, so that setting was reverted. Rust or Go would not reduce size or memory (the runtime and WPF libraries dominate); see the advisor note in the plan.

Not run: the GPT-6.3 Astra advisor and GPT-6.2 Sol subagents named in the plan (this session used Claude Opus 5.5, Sonnet 5.5).

## Codex review, baseline and install test (2026-12-13, evening)

- **Codex review (GPT-6.3 Astra, read-only):** 9 findings, all fixed. Two were high: the update helper opened the shell token without the duplicate right (an elevated update check could fail silently), and choosing Portable while Dockhaven was installed would have reused the installed folder. Others covered the USB toast (an unreadable drive state left it on "Preparing…", a faulted task could crash the UI, same-model devices, watcher races, toast stacking), a cancelled multi-file move being reported with zero items, and the transfer strip showing the newest finished job instead of the running one.
- **Codex tests (GPT-6.2 Sol):** 21 new test cases (340 total, now 341). They exposed two real defects, now fixed: the restart marker could be lost when read at the same time by several callers, and the prayer cache key changed with the Windows number format.
- **F31 audit (Claude Sonnet):** all checks that can run without the installer passed. Fixed: a sky-blue rim on the 16 to 48 px icon frames (the navy tile vanished on black), explicit icons on the Start menu and desktop shortcuts, and the old logo files replaced.
- **Baseline (F01/F02):** `docs/baseline/README.md` and two 10-minute CSV runs. 1.1.6 is +3.3% CPU and +1.4% memory against 1.1.5, handles do not grow. One run per build.
- **Install edition, upgrade over the installed copy:** silent run exited 0, same folder, version 1.1.6 with the new exe, uninstaller and three Start menu entries present, the startup entry unchanged.
- **Totals:** 341 unit tests pass, 85 desktop checks pass (`PASS all checks.`), 37 language files with 0 problems.
- **Still needs a person:** the elevated update test (kit in `1.1.6-update-test-kit`), USB with real devices, clean install and uninstall, desktop right-click with live wallpaper, themes and high contrast.

## 2026-12-14 · Release candidate rebuilt (Windows 10 support, UAC / no-UAC installer)

- Installer: `MinVersion=10.0.19041`; `PrivilegesRequired=lowest` with `PrivilegesRequiredOverridesAllowed=dialog commandline`. Default is per-user with no UAC prompt; "all users" (UAC) is offered on the setup's first dialog, or `/ALLUSERS`; `/CURRENTUSER` forces no-prompt. Upgrade detection reads the uninstall entry from HKCU or HKLM.
- Tested here: silent `/CURRENTUSER` upgrade over the installed copy: exit 0, same folder, version 1.1.6, startup entry unchanged, no HKLM entry created.
- Not tested: `/ALLUSERS` (needs a UAC click) and any real Windows 10 PC. Windows 10 is labelled "under testing" in all READMEs.
- RC desktop suite: 88 PASS, "PASS all checks." (first run had one focus-sensitive Alt+Tab failure; rerun passed). Updater check: pass. Unit tests: 341 passed.

## 2026-12-14 · Stream C implementation and verification

- **F16 · IFileOperation spike passed.** On Windows 11 build 26200, the standalone check used real files in a unique temporary directory and received estimated work callbacks for both copy (2/2 work points) and same-drive move (1/1). A nested folder counted as one source. Copying in place kept both files, and a missing source in a mixed batch left the valid source transferable.
- The native Replace or Skip dialog offered Skip and supported cancellation by closing the window. Both copy and move returned Partly completed when one source landed before a conflict was skipped or canceled. The check read the file contents and verified the unfinished source and existing destination. Skipping the sole source returned Failed under the COM completion rule, with the existing file intact.
- Dockhaven Files now uses the COM path for copy and move, and the strip displays the estimated percentage when Windows supplies work points. COM activation failure selects SHFileOperation before any operation is queued. The operation uses the original owner and collision flags and requests Windows undo with `FOF_ALLOWUNDO` and `FOFX_ADDUNDORECORD`. Explorer Undo was exercised by `--check-explorer-undo` (see the Stream E entry below). Repeat the native check with `Dockhaven.exe --check-transfer-spike <report>`. The integrator owns the full desktop check.
- **F14** Six styles are selectable with examples. Dual city reuses Dockhaven's world-clock city list and defaults to London. WPF tests checked that switching styles did not move the next icon in either dock orientation. Physical DPI and edge rendering remain an integration check.
- **F12** All Apps supports touch hold, New window for launchable desktop executables, hide and restore, and Open All Apps, Manage hidden apps and Refresh app list on both dock icons. The app decides whether a desktop launch can create another window. Real touchscreen input still needs a device check.
- **F06** The dock, expanded card and desktop weather share refresh state. Fake providers verified primary-to-backup order, malformed forecast fallback, preserved last-good data, cached city coordinates, cancellation and retry delays. A live disconnect and resume check remains.
- **F04** Merge the small `Services/LiveWallpaper.cs` hunks for restoring click-through and no-activate styles on reattachment, display changes and after WebView2 initialization. The wallpaper check now verifies the extended styles before testing right-click. Owner-side testing still needs a video and an interactive desktop to exercise real right-click, Explorer restart and display changes.
- **F15** USB arrival now tolerates blank names and distinguishes same-model devices by Windows container ID when available. Removal dismisses stale drive actions and the cards stack on the active display around visible dock windows and the top bar. Unit coverage includes deduplication, fallback names, all four synthetic dock edges and a negative-coordinate 150% display. A flash drive, multi-volume disk, phone, headset, rapid replug and mixed-DPI physical monitors remain hardware checks.
- **F03** The updater matches the running executable to its uninstall entry and selects `/CURRENTUSER` or `/ALLUSERS` explicitly. Setup requests restart under the original user. Unit tests covered registration and encoded arguments, the packaged updater self-check passed and Inno Setup 6.7.3 compiled the installer. The owner must approve UAC on an isolated all-users upgrade and verify one restart under the original standard user.

The Release build completed with zero warnings and errors. The test project passed 372 tests, including 31 additions. All 37 language files passed validation.

## 2026-12-14 · Stream E: robustness fixes (review blockers B3, B4 and should-fix items)

- **B4 · Initial Explorer Undo exercise.** The initial check could pass after COM fell back to Classic. See the round 2 result below for engine-verified evidence. `Dockhaven.exe --check-explorer-undo <report>` (Checks.Transfers.cs, `CheckExplorerUndo`) does a real copy and a real move between temporary folders with the allow-undo flag, opens an Explorer window on the destination, brings exactly that window to the front (no key is sent unless it is the foreground window), sends Ctrl+Z and checks the files. Windows 11 build 26200, run twice: COM copy undone (copy removed, source intact), COM move undone (file back at its source), and the same for the classic engine. This is one PC and one Windows build; it is not a hardware or Windows 10 test. The owner check "Verify Explorer Undo" from the review still stands for a normal desktop (a different Explorer setup, a USB drive, a network share).
- **Engine setting.** `TransferEngine` in settings.json is `Auto` (default, the COM engine) or `Classic` (the older SHFileOperation). Set `"TransferEngine": "Classic"` if Undo ever fails on another PC. An unknown value falls back to `Auto`. Both engines have checks (`CheckFileTransfers` runs COM, then `CheckClassicEngine`).
- **B3 · Prayer places.** A saved place with a missing name or country is dropped on load; a null city or country in either settings file gets the default. The key builders tolerate nulls, and the reminder's first check at startup cannot stop the dock from starting. Tested with partial JSON.
- **File worker.** One failure boundary around the worker and its start: any error ends the job as Failed, the task completes once, no UI dispatch is attempted while the app shuts down, and a queued operation is never retried through the fallback engine (only a COM activation failure, before anything is queued, falls back). The cat's seen-transfer set is pruned when a job is removed.
- **Wallpaper.** Ids become safe file names (hashed unless Dockhaven made them); null names, labels, enums, negative sizes and absurd durations are repaired on load; changes are written to the library and settings together and rolled back, with the error shown, if either write fails; a video that cannot be played is skipped and the playlist moves on; switching between one-video-across-displays and per-display keeps the old layout until the new one has shown a frame; the rotation deadline is checked first and file checks run off the UI thread; identical monitors with no device path are treated as unidentifiable.
- **Weather.** A missing time in the backup forecast is a FormatException, so the retry logic handles it. **USB toast.** All volumes of a drive are collected, free space is read off the UI thread, WMI collections are disposed and nothing is shown for a toast that has closed. **Glass.** The compact dock and the full dock's video branch honour the effective quality (Solid stays Solid).
- Not verified here: the wallpaper switching and rotation fixes need a real video, two displays and an interactive desktop; the USB toast changes need a multi-partition drive. Unit tests: 494 passed (new tests added for every pure rule above). The full `--check` suite was not run in this stream.


## 2026-12-14 · Merged build after the Opus and Astra review

- **Reviews:** Opus 5.5 (SHIP AFTER FIXES) and GPT-6.3 Astra (HOLD). Their findings are in the release notes below; blockers B1 (installer scope), B2 (update recovery), B3 (prayer settings crash) and B4 (Explorer Undo) were fixed in streams D and E and merged.
- **Unit tests:** 504 pass. **Language files:** 37, 0 problems. **Release build:** 0 errors.
- **Explorer Undo (B4):** The merged build exercised Undo on Windows 11 build 26200. Round 2 added an assertion for the actual engine and repeated the checks.
- **Desktop suite on the merged build:** three runs each reached 86 to 87 of about 88 checks. A different focus or input-injection check failed each time (Genie, Alt+Tab with Task Manager, transparent-area click, dock click on an elevated Task Manager). The earlier release candidate fails the same kind of check on this PC while a game launcher is in the foreground and an elevated Task Manager is left open, so these are treated as environment until a run on an idle PC passes 88 of 88. A real crash found by the suite (Settings wallpaper page rebuild) was fixed.
- **Still owner-only:** the elevated automatic update (per-user and all-users, including refusing UAC), real USB drive, Windows 10, two physical displays with real playback, touch hold, themes and high contrast, Explorer Undo on a normal desktop, and a quiet-PC desktop suite run.

## 2026-12-14 · Round 2 implementation and verification

- **N1, Opus 2/4/5/8:** Recovery records the failed release before reopening Dockhaven. Scheduled installs require a newer offer, and a manual check can retry. All-users updates wait for manual approval before downloading or asking for administrator permission. The helper reuses an unchanged observer copy. Setup exit 3010 is success with a reboot pending. A successful update restart removes the staged setup and helper after the update releases its files. The live upgrade and recovery sequence still needs the owner test.
- **N2:** Both standalone transfer checks exited 0 from the self-contained Release build on Windows 11 26200. The Undo check identified IFileOperation and SHFileOperation independently for both copy and move, and Ctrl+Z restored the expected files in all four cases. The spike verified each operation's engine, received 2/2 copy and 1/1 move work points and exercised native Skip and Cancel. Check failure or inconclusive evidence produces a nonzero exit. Auto remains the default, with Classic available in preferences.
- **N3, N4, N5/Opus 6 and N6:** Duplicate registrations for the running folder block in-app updates and show repair steps. Picking a previously failed wallpaper refreshes playback after the save. A typo in the engine setting preserves saved pins and falls back to Auto. Prayer places without both coordinates are discarded, and explicit zero coordinates are accepted.
- **Opus 1/3/9:** Inno Setup 6.7.3 emitted the expected uninstall key with one pair of braces and compiled the installer. The handoff waits up to three minutes. A probe using the installer's SID functions matched the Explorer shell and setup SID in a per-user run, then exited before installation. The production script uses Inno Setup 6's 32-bit Setup runtime. The clean install, actual Startup task and alternate-administrator path still need the owner test. [Inno Setup runtime architecture](https://jrsoftware.org/files/is7-whatsnew.htm)
- **Opus 7:** The tracked plan records the F16 result and one setup with two edition choices. The README identifies the published 1.1.5 downloads and explains the 1.1.6 setup.
- **Verification:** Release build succeeded with zero errors or warnings. The test project passed 525 tests. All 37 language files passed with zero problems. The packaged updater metadata and integrity self-check exited 0. The installer emitted one existing hint about the name of IsAdminLoggedOn. The full desktop suite and Windows 10 remain owner checks.
- **Finding 38 (SKIPPED by design):** The Portable ZIP is no longer uploaded. The release uses the single Dockhaven-Setup exe by owner rule, and the README keeps its 1.1.5 links until the release commit.
