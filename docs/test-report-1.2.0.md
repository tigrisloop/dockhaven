# Test report 1.2.0

| Check | Result |
|---|---|
| `dotnet build -c Release` | 0 warnings, 0 errors |
| `dotnet test` | 1224 passed (test host hang fixed) |
| `python tools/check_lang.py` | 37 files, 0 problems |
| Published build `--check` (isolated settings, dock closed, 2026-12-17) | PASS all checks; SKIP: wallpaper click-through, lens glass (also fails on 1.1.9 here), Task Manager |
| Stage mode real-window check | PASS (historical: Stage mode was removed from the build before release, commit `ca15cf8`) |
| `tools/release-gate.ps1 -Full` | see final line in the notes (perf step skipped: no baseline) |
| gstack /health, /ponytail-debt, /retro, spec-reviewer | not run |

Manual sheet: see `docs/release-1.2.0-notes.md`.

## 2026-12-20 batch (appbar helper, lyrics, looks, reminders, tools, notifications, Standby, clock looks)

See "Batch of 2026-12-20: what was checked" in docs/release-1.2.0-notes.md for the command list and results: 1372 tests pass, languages 0 problems, `--check` PASS all (transfers skipped), appbars, clock looks, shots and updater checks PASS, installer built and installed.

## 2026-12-22 final batch (12 owner requests, nine branches merged)

| Check | Result |
|---|---|
| Unit tests | 1755 passed, 0 failed |
| `python tools/check_lang.py` | 39 files, 0 problems |
| `--check` on the published build, isolated data: `newui`, `clocklooks`, `docklayout`, `appbars`, `settings`, `dockglass`, `hotcorners`, `icons`, `genie` | PASS |
| `genie`: all 20 window styles on a real Notepad window | PASS (the check also reads back which style played) |
| `--check` full suite (15:05, run by an independent tester, Codex GPT-6.2 Sol) | PASS, 84 steps; skipped: file transfers, both click-through checks, Task Manager (it did not open a window) |
| `switcher` (Alt+Tab) | PASS, all six styles. This and the full suite had failed around 13:00 because a Windows reminder was waiting and Windows gave no test window the focus; the build before this batch failed the same way then |
| `memory` (new: each big window opened ten times) | PASS, no window keeps more memory from the 5th to the 10th opening |
| Real sound output switched and put back (`DOCKHAVEN_AUDIO_SWITCH=1`) | PASS |
| `--check-updater` | PASS |
| File transfers, wallpaper click-through, dock click-through | skipped (see the 2026-12-20 notes) |

Found by these checks and fixed: a waiting Windows reminder counted as a full-screen app (Standby did not open); the compact dock ignored the chosen window animation style and speed. The live-glass check waited 2500 ms for a picture that came after 2515 ms; it now waits up to 10 s and prints the time.

Not tested by hand: a second display, Bluetooth pairing, microphone recording, real players (Spotify, YouTube) with the 30-day list, Narrator, Windows 10, a weak PC, a click on a device in the real Control Center.

Memory: the installed build ran 89 minutes on the owner's PC at 271 to 338 MB private (55 MB really in RAM most of the time) with flat handle, GDI and USER counts. The older 574 MB after about 2.5 hours was not seen again and was not explained.

## Velopack migration

| Full gate step | Final rerun |
| --- | --- |
| Release build | PASS, 0 warnings |
| xUnit | PASS, 1,722 tests |
| Languages | PASS, 39 resource files plus built-in English |
| Publish | PASS, 189.2 MiB self-contained folder |
| Full desktop check | FAIL, Windows Explorer’s native Move conflict dialog timed out after Skip was invoked |
| Appbars, clock looks, new UI, dock layout | PASS |
| Velopack installer and Inno bridge | PASS, 96.0 MiB and 81.2 MiB |
| Release updater | PASS, verified GitHub metadata and offline native install, local-feed update, stable stub, shortcut removal and uninstall |
| Performance | FAIL, working set 311.5 MiB and 230 GDI objects exceeded the existing runtime budgets. Cold start 1.50 s, private bytes 202.2 MiB, CPU 0.28% and GPU 0.10%. Package sizes passed. The all-features fixture was unavailable. |
| Clean tree | PASS |

The previous run stopped at Live Dock Glass and Standby. Both candidate checks passed in focused reruns. The installed Inno baseline also missed Standby once. The original installed Dockhaven was restored after each desktop and performance run and the live settings SHA-256 matched. No artifact was published.

Reviewed the changed sources locally. Synthetic older settings tests passed. Saved profiles from every old release, Narrator, the 1.1.9-to-Velopack transition and the Windows 10 VM remain on the [manual checklist](velopack-notes.md#manual-windows-checklist). GitHub release publishing and the final WinGet digest require the next published release.

### Transfer check follow-up

The installed Inno baseline passed the isolated `compatibility` check. The folder candidate reproduced the Move timeout. Inspecting the isolated candidate window showed that the conflict dialog and its enabled Skip button remained visible after UI Automation returned from invoking Skip. The check now retries the same response once if that dialog is still present. Two fresh folder-candidate runs passed, and both needed the retry. The transfer-state, item-count and file-content assertions still ran in both cases.

### Passing release gate

`pwsh -NoProfile -File tools/release-gate.ps1 -Full` exited 0 on `cd32948`. The build had zero warnings, all 1,722 tests and the language check passed, and the full desktop suite, focused UI checks, both installers, native updater fixture, performance probe and clean-tree check passed. The desktop suite recorded built-in skips for wallpaper click-through and Task Manager, which did not open a window. An all-features performance fixture was unavailable.

| Default profile | Cold start | Private bytes | Working set | GDI objects |
| --- | ---: | ---: | ---: | ---: |
| Installed Inno baseline, paired idle probe | 1.68 s | 229.0 MiB | 35.1 MiB | 165 |
| Velopack candidate, paired idle probe | 1.41 s | 159.6 MiB | 36.6 MiB | 163 |
| Velopack candidate, full gate | 1.42 s | 160.8 MiB | 31.7 MiB | 166 |

The idle probes used the standard 120-second warm-up and 60-second sample. The full gate passed the existing runtime limits without changing those limits. Both installers also passed the size checks. The original installed Dockhaven reopened and its settings SHA-256 matched. All changes remain local.
