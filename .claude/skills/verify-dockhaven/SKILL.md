---
name: verify-dockhaven
description: Prove a Dockhaven (WPF dock) change in the real running app. Use when something visible or window-related changed and unit tests cannot show it. Only the orchestrator may run it, because it closes the owner's dock.
---

# Verify Dockhaven

## Before
- Only the session that leads the job runs the app. Builders and reviewers never start Dockhaven.exe, --check or a setup.
- Dockhaven is single-instance. The script closes the owner's dock and starts it again through explorer.exe (a dock started from an agent shell dies with that shell). Tell the owner in one line first.
- `--check` opens and moves real windows. It runs on a temporary data folder. Never set DOCKHAVEN_DATA to %LOCALAPPDATA%\Dockhaven.

## Launch (publish once)
`dotnet publish -c Release -p:PublishProfile=WindowsInstaller -o <tree>/artifacts/pub`

## Doctor
`git -C <tree> log -1 --format=%h` is the commit you want, and `<tree>/artifacts/pub/Dockhaven.exe` is newer than it.

## Drive
`powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-dockhaven/run-check.ps1 -Exe <abs exe> [-Mode <mode>] [-Shots <abs folder>]`
Run it in the foreground with the longest timeout. Modes: full suite (no -Mode), newui, appbars, minimize, clocklooks, docklayout, settings, shots, icons, memory, genie, hotcorners, switcher, dockglass, compatibility (see Checks.cs).

The full suite and the modes do not open most windows added in 1.2.1: see [features/added-in-1-2-1.md](features/added-in-1-2-1.md) and report those as not verified unless they were driven by hand.

## Pictures without a running dock
`Dockhaven.exe --preview-shot <png>`, `--alttab-shot <png>` and `--island-shot <png>` render the dock preview, the 3D switcher and the island off screen and exit. They do not get a temporary data folder by themselves: set DOCKHAVEN_DATA to a temp folder first.

## Evidence
The report path is printed. A pass is exit 0 and a last line `PASS all checks (full suite).` or `(only <mode>).`. The script exits 0 only for such a pass. A SKIP line means that part was not run: say so. Keep the report and PNGs; copy what proves the claim into the item's ticket.

## Cleanup
The script restarts the owner's dock itself. Temp data folders may stay. Never kill by name outside the script.
