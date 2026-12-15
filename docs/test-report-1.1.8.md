# Dockhaven 1.1.8 test report

Built from branch `release/1.1.8` (base: 1.1.7, commit `7e046c7`) on 2026-12-15, all local. Nothing was pushed, tagged, published or posted. Test PC: Windows 11 Pro build 26200, one development machine. Per-feature details and decisions are in `docs/release-1.1.8-notes.md`; the security tables are in `docs/security-review-1.1.8.md`.

## What passed

| Check | Result |
|---|---|
| `dotnet build -c Release` | 0 warnings, 0 errors |
| `dotnet test Tests/Dockhaven.Tests.csproj -c Release` | 959 passed, 0 failed (1.1.7 had 581 after removing the cat tests). Run several times; the known "test host does not exit" hang (about 1 run in 6, also on 1.1.7) happened once and the results were already printed |
| `python tools/check_lang.py` | 37 language files, 0 problems; every new text is in all 37 (34 machine-translated, a starting point to review) |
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

- **`Dockhaven.exe --check` (the desktop suite).** It opens real windows and its wallpaper check presses Win+D. Your own dock is running on this PC and you asked that it is never replaced or disturbed, so it was not run. Run it on an idle PC (the first two lines of the manual sheet).
- **Any new window, menu or setting on screen.** Everything below was tested by unit tests and by reading code, not by looking at the real app: theme import and preview, folder stacks, dock groups, per-app rules, brightness widget, world-clock search, region picker (copy text from screen), Bluetooth toast, Control Center edit mode, scene wallpapers in the real wallpaper window, closing animation, modern icons, workspaces, plugins tile and enable warning, the Settings rows for all of them.
- **Real update flows** (per-user, all-users, elevated, standard user, UAC off, another administrator), see `docs/update-test-matrix-1.1.8.md`.
- Windows 10 (19041+), a second display, mixed DPI, a real flash drive, a Bluetooth headset or mouse.
- Opening a real workspace (starting programs and placing their windows).

## Defects found while testing (all fixed)

| Defect | Found by | Fix |
|---|---|---|
| Plugin Quick Search rows matched every search (rank arithmetic wrapped around `int.MaxValue`) | New unit test | Fixed; test kept |
| `ClockLayoutTests` failed whenever the order of tests changed (no WPF application yet) | Adding tests | `Tests/TestApplication.cs` |
| Built-in look "sakura" failed the accent contrast floor on export | Theme file tests | Accent floor 2.0 (it is a highlight, not text) |
| Full-screen region picker could stay up if the keyboard went elsewhere | Final security pass | Cancels itself after 90 s |
| Empty workspace opened silently | Final pass | Says it is empty |

Known and not fixed: `WeatherRecoveryTests.CachedCoordinatesWorkWhenGeocodingGoesOffline` is flaky on its own (shared state between weather tests, not from this work).

## Manual test sheet (needs you)

1. On an idle PC run `Dockhaven.exe --check` from the portable folder. Expect `PASS all checks.`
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
