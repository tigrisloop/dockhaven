# Dockhaven 1.1.8 test report

Built from branch `release/1.1.8` (base: 1.1.7, commit `7e046c7`) on 2026-12-15, all local. Nothing was pushed, tagged, published or posted. Test PC: Windows 11 Pro build 26200, one development machine. Per-feature details and decisions are in `docs/release-1.1.8-notes.md`; the security tables are in `docs/security-review-1.1.8.md`.

## What passed

| Check | Result |
|---|---|
| `dotnet build -c Release` | 0 warnings, 0 errors |
| `dotnet test Tests/Dockhaven.Tests.csproj -c Release` | 960 passed, 0 failed (1.1.7 had 581). Run several times; the known "test host does not exit" hang (about 1 run in 6, also on 1.1.7) happened once and the results were already printed |
| `python tools/check_lang.py` | 37 language files, 0 problems; every new text is in all 37 (34 machine-translated, a starting point to review) |
| Published portable `--check` (desktop suite, 2026-12-16, this PC, dock closed during the run, isolated settings) | `PASS all checks.` after two fixes (below): 91 PASS lines, 2 SKIP (wallpaper click-through needs `DOCKHAVEN_TEST_VIDEO`; Task Manager did not open a window). Two checks were added for 1.1.8 and pass: a workspace opens a real program (Character Map), puts it where saved, leaves it alone when already open, and reports a missing program as failed; all ten 3D scenes draw a first frame in the real wallpaper window |
| Install on this PC | `Dockhaven-Setup-1.1.8.exe /VERYSILENT` over 1.1.7 (per-user, same folder): uninstall entry reads 1.1.8, the dock starts, loads the existing settings (settings.json byte-identical; the cat settings removed and the new settings added at their defaults), no errors in the log. Settings were copied first to `%LOCALAPPDATA%\Dockhaven\pre-1.1.8-install-20261216-075758` |
| Published portable `--check-updater` | `PASS release updater selected installed and portable assets, skipped old and prerelease versions, verified SHA-256 and rejected tampered assets.` |
| Self-contained publish, WindowsPortable profile | `Dockhaven.exe` 75.8 MB, file version 1.1.8+00ff4f3 |
| Inno Setup `/DAppVersion=1.1.8` | Compiled: `Dockhaven-Setup-1.1.8.exe` 70.8 MB (one hint about `IsAdminLoggedOn`, from the existing script) |
| Secrets scan of everything added since 1.1.7 | No keys, tokens or private keys found |
| Shaders | All ten wallpaper scenes compiled and were looked at in a browser (software WebGL) |

Artifacts (outside the repository): `C:\Users\abbas\.t3\scratch\2026-11-30-suggest-features-to-add-to-76394d75\release-1.1.8-artifacts\`

| File | SHA-256 |
|---|---|
| `Dockhaven-Setup-1.1.8.exe` | `380EFA85CA4121D773951531E67D99B112C3360581AE95060042BC3B1175BE1A` |
| `Dockhaven-Portable-1.1.8.exe` | `CF24F1876B281CC139EF6828F9D9210F608134D69F3E7D9B3708BBAA7796AE4F` |
| `Dockhaven Recovery.exe` | `F9855A489746965BA26B2B87C622E5FAD196DA380D205FF02955871D3708E62F` |

## What was NOT run

- The wallpaper click-through check (it needs a test video in `DOCKHAVEN_TEST_VIDEO`) and the Task Manager Alt+Tab check (Task Manager did not open a window).
- **Any new window, menu or setting looked at by a person.** The desktop suite exercised workspaces and the scenes only; these were tested by unit tests and by reading code, not by looking at the real app: theme import and preview, folder stacks, dock groups, per-app rules, brightness widget, world-clock search, region picker (copy text from screen), Bluetooth toast, Control Center edit mode, scene wallpapers in the real wallpaper window, closing animation, modern icons, workspaces, plugins tile and enable warning, the Settings rows for all of them.
- **Real update flows** (per-user, all-users, elevated, standard user, UAC off, another administrator), see `docs/update-test-matrix-1.1.8.md`.
- Windows 10 (19041+), a second display, mixed DPI, a real flash drive, a Bluetooth headset or mouse.
- Opening a workspace of several programs from the dock menu, Start or Quick Search (the suite opened one program through the same code).

## Defects found while testing (all fixed)

| Defect | Found by | Fix |
|---|---|---|
| Plugin Quick Search rows matched every search (rank arithmetic wrapped around `int.MaxValue`) | New unit test | Fixed; test kept |
| `ClockLayoutTests` failed whenever the order of tests changed (no WPF application yet) | Adding tests | `Tests/TestApplication.cs` |
| Built-in look "sakura" failed the accent contrast floor on export | Theme file tests | Accent floor 2.0 (it is a highlight, not text) |
| Quick Search ranked "Language" above "Display" for the query DISPLAY in Turkish (Fix C left "display" only as the start of three aliases) | Desktop suite, `Checks.QuickSearch.cs` | Exact alias "display" on the Display page; unit test added |
| Start search no longer found Control Panel (and the Settings and Task Manager shortcuts) by their aliases, because Fix C dropped them from the search list | Desktop suite, `CheckRecentStart` | The Start shortcuts are back in the list |
| Full-screen region picker could stay up if the keyboard went elsewhere | Final security pass | Cancels itself after 90 s |
| Empty workspace opened silently | Final pass | Says it is empty |

Known and not fixed: `WeatherRecoveryTests.CachedCoordinatesWorkWhenGeocodingGoesOffline` is flaky on its own (shared state between weather tests, not from this work).

## Manual test sheet (needs you)

1. Done on this PC: `Dockhaven.exe --check` printed `PASS all checks.`
2. **Install:** run `Dockhaven-Setup-1.1.8.exe` as a standard user (per-user) and as administrator (all users); upgrade over 1.1.7; uninstall. Windows 10 and 11.
3. **Update (Fix A):** with a private release feed, update per-user, all-users, as administrator, as standard user, and with UAC off (same-token path, never run on a real PC).
4. **Live wallpaper (Fix B, X4, item 18):** switch on and off without Apply; no WebView2 runtime; choose a scene on two virtual desktops and switch between them; fullscreen game pauses it; battery saver pauses it; two displays.
5. **Search (Fix C):** Quick Search (Alt+Shift+Space): "power options", "mouse", "environment variables", "الشاشة"; each opens the right page. Type "workspaces" and "hello" (with the sample plugin).
6. **Themes:** theme by sun (set the prayer city first), accent from wallpaper, import and export a theme file, import a bad file.
7. **Dock:** per-app rules menu; folder as stack; new app group; brightness widget (add from the widget list); Always on top; End process; closing animation (close a window from its preview card, then close Notepad with unsaved text: no effect should play over the question); modern app icons (YouTube, WhatsApp, Chrome pinned).
8. **Workspaces:** open three programs, save, close them, open the workspace from the dock menu, Start and Quick Search; pin it; open it again with a program running; an administrator program is listed as failed.
9. **Plugins:** copy `docs/sample-plugins/hello-links` into `%LOCALAPPDATA%\Dockhaven\plugins`, Settings, Plugins, Enable (read the warning, try No first), then edit the file and see it turn off.
10. **Control Center:** Edit layout, move and hide cards, restart; Bluetooth devices card with a connected device.
11. **Other:** copy text from the screen (Quick Search command and the optional Alt+Shift+T), Bluetooth connect toast, world clock search ("Sydney", "مدينة"), notification badges, Keep awake, USB eject.
12. Arabic: RTL for every new Settings row, Control Center edit mode, workspace and plugin cards.
13. Light, dark and high contrast (modern icons switch to the originals in high contrast).
