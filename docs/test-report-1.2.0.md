# Test report 1.2.0

| Check | Result |
|---|---|
| `dotnet build -c Release` | 0 warnings, 0 errors |
| `dotnet test` | 1224 passed (test host hang fixed) |
| `python tools/check_lang.py` | 37 files, 0 problems |
| Published portable `--check` (isolated settings, dock closed, 2026-12-17) | PASS all checks; SKIP: wallpaper click-through, lens glass (also fails on 1.1.9 here), Task Manager |
| Stage mode real-window check | PASS (historical: Stage mode was removed from the build before release, commit `ca15cf8`) |
| `tools/release-gate.ps1 -Full` | see final line in the notes (perf step skipped: no baseline) |
| gstack /health, /ponytail-debt, /retro, spec-reviewer | not run |

Manual sheet: see `docs/release-1.2.0-notes.md`.

## 2026-12-20 batch (appbar helper, lyrics, looks, reminders, tools, notifications, Standby, clock looks)

See "Batch of 2026-12-20: what was checked" in docs/release-1.2.0-notes.md for the command list and results: 1372 tests pass, languages 0 problems, `--check` PASS all (transfers skipped), appbars, clock looks, shots and updater checks PASS, installer built and installed.
