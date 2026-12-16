# Dockhaven 1.1.9 test report

Built from branch `release/1.1.9` (base: 1.1.8, `main` at `862e627`) on 2026-12-16, all local. Nothing was pushed, tagged, published or posted. Test PC: Windows 11 Pro build 26200, one development machine, one display.

## What passed

| Check | Result |
|---|---|
| `dotnet build -c Release` | 0 warnings, 0 errors |
| `dotnet test Tests -c Release` | 1132 passed, 0 failed (1.1.8 had 960). The known "test host crashed" abort happens in some runs (also on released 1.1.8, 2 of 4 runs); a run counts only when it finishes without "crashed" |
| `python tools/check_lang.py` | 37 language files, 0 problems; every new text is in all of them (34 machine-translated, a starting point to review; Arabic and Turkish written by hand) |
| Published portable `--check` (this PC, isolated temp data folder) | `PASS all checks.` 93 PASS, 2 SKIP (wallpaper click-through needs `DOCKHAVEN_TEST_VIDEO`; Task Manager did not open a window). One earlier run failed once in `CheckStableDockGlass` ("Dock resize replaced the live frame before the next capture", a timing check) and passed on the rerun with nothing changed; treat it as a flaky check and run it on an idle PC. `settings.json` was byte-identical afterwards |
| Published portable `--check-updater` | passed (exit 0) |
| `Dockhaven.exe --mcp` with no dock running (real exe) | answers the request with the JSON-RPC error "Dockhaven is not running, or MCP is switched off", exit 1. This found a real bug (the bridge hung on the UI thread), fixed |
| Installer | `ISCC /DAppVersion=1.1.9` built `Dockhaven-Setup-1.1.9.exe` (74 MB) in `C:\Users\abbas\dev-tools\installer119`. Built only: not installed or run |
| Old settings | Feature settings from 1.1.8 (this PC's real file) and older backups load without an error; an old file without the new fields gets defaults that are all off |
| Glass lens (`--check`, published build) | live lens frames produced; the rendered picture was viewed. CPU while the check ran: about 18 percent of one core with the lens, about 14 percent Classic (busy PC, so only a rough guide). Windows 10 and other GPUs not tested |
| Audio | `AudioOutputs.List` returned 4 outputs with 1 default on this PC |

## What was NOT run

- Any feature on screen with real input: hot corners, radial menu, desktops overview, music tint, Quick Search strip, keyboard layout and Azkar widgets, profiles, Ask AI window, MCP popups. Logic is covered by unit tests; the look and feel needs you.
- Two or more virtual desktops, a second display, music playing, a laptop on battery, a real Wi-Fi name.
- Real Claude Desktop or Claude Code against the MCP server; Ask AI with a real key or Ollama.
- gstack `/health` before and after, `/security-review` as an agent (the review was by hand, `docs/security-review-1.1.9.md`), and a clean-PC measurement of the glass lens (the number above was taken while the check suite was running).
- The installer on a clean PC, Windows 10, admin and standard user.

## Defects found while testing (all fixed)

| Defect | Cause | Fix |
|---|---|---|
| `--mcp` hung forever with no dock running | the bridge was waited on from the WPF UI thread while its awaits needed that thread | run it off the UI thread |
| MCP: a field with the wrong type (`"jsonrpc": 2`) threw out of the handler | `GetValue<string>` on a number | wrong types give an "Invalid request" reply |
| Ask AI key could go to another address after an imported settings file | key was not tied to a host | key stored with its host; backup restore drops `Mcp` and `AskAi` |
| Ask AI: an empty `choices` array threw | indexing an empty array | read as "no answer" |

Open, not fixed: the test host crash (not caused by 1.1.9; the blame run points at `TransferProgressTests`, which is not reproduced by running it with the tests that create the WPF Application; root cause not found); the `CheckStableDockGlass` timing flake.

## Manual test sheet (needs you)

1. Install `Dockhaven-Setup-1.1.9.exe` over 1.1.8: the dock starts, settings are as before, every new feature is off.
2. Hot corners (Settings): switch on, set a corner to "Show desktop", hold the pointer in it; a second display behaves the same.
3. Radial menu: Alt+Shift+R, pick an item with the mouse and with the arrow keys; edit the 8 items in Settings.
4. Desktops overview with 2+ virtual desktops: click a desktop, windows listed under the right one.
5. Profiles: make one that switches by Wi-Fi name or time; the dock's pins change and change back.
6. Auto-hide on a second display's dock.
7. Control Center: switch audio output; Bluetooth headset hands-free twin is hidden.
8. Play music: dock accent follows the cover; switch off in Settings.
9. Laptop on battery: set the low battery alert to 20 percent and check the message.
10. MCP: Settings, MCP, switch on and allow `list_pinned_apps`; paste the Claude Desktop config; ask Claude to list your pinned apps. Set `pin_app` to "Ask each time" and check the popup; leave it unanswered 60 seconds (counts as No). Try `read_notifications`: it always asks.
11. Ask AI: Settings, Ask AI, switch on, own key or Ollama (`http://localhost:11434/v1`, a model you have). Alt+Shift+A on a Notepad window: the text is shown, nothing is sent until Send. Try a wrong key, an empty answer (stop Ollama) and an Arabic answer (right-to-left).
12. Backup, restore: after restoring a backup, MCP and Ask AI are off.
13. Glass lens: Settings, Glass style, Lens; try a busy wallpaper, check icons stay readable, turn on battery saver (falls back to Classic with a message).
14. Windows 10, a standard user (not admin), 3 displays, Narrator on the new controls.
