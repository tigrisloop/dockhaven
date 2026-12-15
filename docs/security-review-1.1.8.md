# Security review and bug hunt, Dockhaven 1.1.8

Scope read by hand: PhoneShare, the update chain, keyboard hooks, notifications, ShortcutPolicy and every Process.Start path, live wallpaper host mapping, backup restore and JSON loaders, Wi-Fi, AppLog and the diagnostic report, the workflows, the git history. Tools: build with warnings as errors (0 warnings), a pattern scan of all 400 newest commits on every ref for keys, tokens and private keys (none found; the only secret is `SIGNPATH_API_TOKEN` in GitHub Secrets). I ran no external scanner (no `/security-review` skill is available in this session).

## Findings

| Severity | Where | What an attacker could do | Fix |
|---|---|---|---|
| Medium | `Services/Notifications/NotificationFeed.cs` `Activate` | Any local app can put a protocol link in a toast. Clicking it opened any non-file scheme, including `ms-msdt:`, `search-ms:`, `ms-appinstaller:` and `ms-word:ofe\|u\|https://...` | `NotificationLinkPolicy` refuses those schemes and links over 2048 characters. Fixed, tested |
| Low | `Services/SettingsBackup.cs` `Import` | A crash or full disk during restore left a half-written settings file | Written to a temporary file, then moved over. Fixed, tested |
| Low | `Widgets/NasWidget.cs` | `net` was started by bare name with one command string | Full path to `net.exe` in the Windows folder, arguments one by one. Fixed |
| Low | `Services/PhoneShare.cs` | The secret in the address was compared with a normal string compare | Fixed-time compare. Fixed, tested |
| Low | `Services/PhoneShare.cs` | A device on the same network can hold the 16 connection slots for 10 s each with half-open requests (no secret needed) | Not changed: short, LAN only, needs a hostile device on the network. Open |
| Low | `Services/LiveWallpaper.cs` | The video's whole folder is mapped to the wallpaper page with `Allow`; only Dockhaven's own static page runs there, and file names are encoded | Not changed: switching to `DenyCors` needs a playback test on a real desktop. Open |
| Info | `AppLog` | Messages can contain file paths (user name). The log stays on the PC and is not part of the diagnostic report (version, Windows build, optional HRESULT only) | None |
| OK | Update chain | Pipe and events limited to the user's SID, helper checks parent pid, session, logon and shell; installer is hashed while held open; arguments quoted | None (see updater wiki page) |
| OK | Key hooks, Wi-Fi | Nothing stored or logged; the Wi-Fi password goes only to the Windows API | None |
| OK | Workflows | Actions pinned to commit SHAs, `permissions: contents: read`, pull requests from forks get no secrets, release must be on `main` | None |
| OK | Dropped files | Arguments passed one by one, never as one string | None |

## Bugs

| Bug | How to reproduce | Root cause | Fix | Test |
|---|---|---|---|---|
| Closed dock window stays alive and a stale timer keeps firing | Turn the Advanced dock off and on in Settings several times, then change the wallpaper | `MainWindow.DockGlass` hooked three static events (`ThemeManager.MaterialsChanged`, `SystemEvents.UserPreferenceChanged`, `WallpaperGallery.Applied`) with lambdas and never unhooked them | Named handlers, removed in `Closed` | None automatic: `MainWindow` cannot be built in a unit test. Manual: repeat the toggle 10 times and watch memory in Task Manager |
| Top bar leaks the same way | Toggle the widget top bar | `SystemParameters.StaticPropertyChanged` lambda never removed | Named handler, removed in `OnClosed` | Same as above |
| An async handler that hits a full disk or a vanished drive closes the whole dock | Delete or paste on a drive that is removed mid-way (28 `async void` handlers have no top-level catch) | The normal run had no `DispatcherUnhandledException` handler | Environment errors (IO, access, Win32, COM, HTTP, cancel) are logged and the app keeps running; any other error still crashes with the report | `App.IsRecoverable` unit-tested |
| Test run sometimes does not exit after all tests passed | About 1 run in 6, also on the untouched 1.1.7 base | Not found. A hang dump exists in `Tests/TestResults` | None | None |

Could not reproduce, with evidence: widgets subscribe to `UiText.Current.PropertyChanged` and never unsubscribe (about 30 widgets). Dock rebuilds would then keep old widgets alive. Not measured; needs a memory run after repeated rebuilds. The tests that touch this (`ScreenReaderAuditTests`) clear the subscribers by reflection, which suggests the author knew.

## Final pass (all new code of Phase 3 and 4)

Read again: theme files, workspaces, plugins, web search keywords, system commands, the OCR picker, desktop wallpaper paths, the Bluetooth watcher, folder stacks and groups. Each outside input was followed from where it enters (a file, a settings file, a backup, a plugin folder, a device name, a web address) to where it acts.

| Severity | Where | What could go wrong | Fix |
|---|---|---|---|
| Medium | `Services/Plugins.cs` `FindSearch` | Rank arithmetic added to `int.MaxValue` and wrapped to a negative number, so every plugin entry matched every search (a plugin row would show for any text). Found by the first test | Fixed: no match is skipped before any addition; test `QuickSearchFindsOnlyEnabledPluginsAndShowsTheSite` |
| Low | `Services/ScreenTextGrab.cs` | The full-screen region picker could stay on screen if the keyboard went to another window (Esc needs focus; right-click still worked) | Fixed: it cancels itself after 90 seconds |
| Low | `Services/Plugins.cs` `copy-text` | A plugin can put any text on the clipboard when its button is clicked (a replaced payment address is the classic abuse) | Not changed: it is one of only two actions, only on a click, the plugin is off until enabled after a warning, and a changed file turns it off. Named in `docs/PLUGIN_SDK.md` |
| OK | Workspaces | Targets come from the settings file or a backup. Checked when the file loads (`Workspaces.Clean`), when a backup is restored (`ShortcutPolicy.Clean` removes bad targets and arguments), and again before every start (`Acceptable`: a full-path `.exe` or a Windows app, never a script, a network path, a web page or a command) | None |
| OK | Plugins | Data only: 64 KB cap, depth 8, strict JSON, every string cut, 50/20/20 counts, `http`/`https` only with no user info, links ignored, id equals folder, approval tied to the file hash, address shown in the row and the tooltip, action re-checked when run | None |
| OK | Theme files | 16 KB cap, hex colours only, contrast and opacity floors, unknown fields ignored, preview before keep | None |
| OK | Web keywords, system commands | Only `http`/`https` with exactly one `{q}`; the words are percent-encoded; restart, shut down, sign out and empty bin ask first | None |
| OK | Bluetooth, world cities, brand icons | Names are shown as text only; the city list and the icon set are bundled, read-only data | None |
| OK | Scenes | Own shaders, no network, no outside code; the page is built from files inside the app and ids come from a fixed list | None |

Bugs found in the final pass: the rank wrap-around above (a bug and a security issue), and an empty workspace opened silently (now says it is empty).
Not done: no external scanner, no fuzzing beyond the unit tests, nothing run against a live PC.
