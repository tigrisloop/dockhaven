# Test report 1.2.1

Run on 2026-12-30 on the build of branch `release/1.2.1`, on one Windows 11 PC with one display.

| Check | Result |
|---|---|
| `dotnet build -c Release` | 0 warnings, 0 errors (baseline 0) |
| Unit tests | 4897 passed, 0 failed |
| `python tools/check_lang.py` | 39 files, 0 problems |
| Published app, `--check` full suite (own data folder) | PASS; skipped: wallpaper click-through, Task Manager did not open a window |
| `--check` modes `appbars`, `clocklooks`, `newui`, `docklayout` | PASS |
| Installer (Velopack pack) | PASS |
| Updater check with a local feed | PASS |
| Bridge from the old Inno installer | PASS |
| Speed probe against the budget | PASS within budget; publish folder 192.1 MB, installer 96.9 MB |
| `tools/release-gate.ps1 -Full` | GATE PASS |

Speed against 1.2.0, with all features on and default settings: see `docs/perf-1.2.1.md`. Default settings are within the limits. With every feature switched on, memory and GDI objects are above the limits that were set on 1.2.0.

## Reviews

Every item was reviewed by an agent that did not write it. The whole release then had three reviews by area, with security and privacy in each, and a second check of their fixes: see `docs/security-review-1.2.1.md`, `docs/security-review-1.2.1-windows.md` and `docs/security-review-1.2.1-settings.md`. The review of the last part of tiling (feature 23) is listed under Open.

## Not checked

- Nothing was tried by hand with a second display, on Windows 10, on a laptop, with Narrator, with a real AI provider or a real microphone. The steps are in `docs/tester-sheet-1.2.1.md`, `docs/tester-sheet-windows10.md`, `docs/tester-sheet-narrator.md` and `docs/tester-sheet-issue-7.md`.
- Install, update and uninstall on a clean Windows were not run.

## Open

- The review of the keyboard, Settings and wiring part of tiling, and of the fixes to its first parts, had not finished.
