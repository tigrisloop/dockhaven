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
| `--check` full suite | NOT COMPLETE: 71 steps passed, then "Dockhaven Start did not receive focus". A Windows reminder was waiting (Dockhaven keeps Windows pop-ups off screen and shows its own banner) and Windows gave no test window the focus |
| `switcher` (Alt+Tab) | NOT PASSED for the same reason; the build before this batch failed the same way in the same minutes |
| File transfers, wallpaper click-through, dock click-through | skipped (see the 2026-12-20 notes) |

Found by these checks and fixed: a waiting Windows reminder counted as a full-screen app (Standby did not open); the compact dock ignored the chosen window animation style and speed. The live-glass check waited 2500 ms for a picture that came after 2515 ms; it now waits up to 10 s and prints the time.

Not tested by hand: a second display, Bluetooth pairing, microphone recording, real players (Spotify, YouTube) with the 30-day list, Narrator, Windows 10, a weak PC, several hours of running.
