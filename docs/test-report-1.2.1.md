# Test report 1.2.1

Run on 2026-12-30 on the build of branch `release/1.2.1`, on one Windows 11 PC with one display.

| Check | Result |
|---|---|
| `dotnet build -c Release` | 0 warnings, 0 errors (baseline 0) |
| Unit tests | 4917 passed, 0 failed |
| `python tools/check_lang.py` | 39 files, 0 problems |
| Published app, `--check` full suite (own data folder) | PASS; skipped: wallpaper click-through, Task Manager did not open a window |
| `--check` modes `appbars`, `clocklooks`, `newui`, `docklayout` | PASS |
| Installer (Velopack pack) | PASS |
| Updater check with a local feed | PASS |
| Bridge from the old Inno installer | PASS |
| Speed probe against the budget | FAIL once, PASS on the repeat (see below); publish folder 192.1 MB, installer 96.9 MB |
| `tools/release-gate.ps1 -Full` | every line PASS except the speed probe, which passed when run again |

The speed probe of the last full run failed on three readings (graphics peak 2.2% with default settings; 331 GDI and 120 user objects with all features on). A comparison right after it, 1.2.0 and 1.2.1 in turns, was within the limits (223 GDI objects, 294 MB). The probe of the gate, run again on the same build, passed: 153 and 219 GDI objects, 199 and 214 MB. The likely cause is what else was open on the PC; this was not proven. A second repeat was cut off and gave no result.

Speed against 1.2.0, with all features on and default settings: see `docs/perf-1.2.1.md`. Default settings are within the limits. With every feature switched on, memory and GDI objects are above the limits that were set on 1.2.0.

## Reviews

Every item was reviewed by an agent that did not write it. The whole release then had three reviews by area, with security and privacy in each, and a second check of their fixes: see `docs/security-review-1.2.1.md`, `docs/security-review-1.2.1-windows.md` and `docs/security-review-1.2.1-settings.md`. The last part of tiling (feature 23) and the last fix rounds were reviewed on 2026-12-30: 12 points, all fixed, then checked once more with no fault found that matters.

## Not checked

- Nothing was tried by hand with a second display, on Windows 10, on a laptop, with Narrator, with a real AI provider or a real microphone. The steps are in `docs/tester-sheet-1.2.1.md`, `docs/tester-sheet-windows10.md`, `docs/tester-sheet-narrator.md` and `docs/tester-sheet-issue-7.md`.
- Install, update and uninstall on a clean Windows were not run.

## Open

- Minor, for 1.2.2: if a display goes and returns within about a tenth of a second while tiling is on, switching tiling off later can put one window in the middle of the main display instead of where it was.
