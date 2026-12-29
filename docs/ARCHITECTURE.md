# How Dockhaven is built

A short map for contributors. Dockhaven is one WPF application (`Dockhaven.csproj`, C# on .NET 10, `net10.0-windows`) with no separate server or database. Settings are JSON files in `%LOCALAPPDATA%\Dockhaven`.

## Windows you see

| Piece | Files | What it is |
| --- | --- | --- |
| The dock | `MainWindow*.cs`, `MainWindow.xaml`, `DockWindow*.cs`, `DockGlass`/`Overlays.cs` | The main window. It is split into many `MainWindow.<Topic>.cs` partial files (Alt+Tab, top bar, island, keyboard, notifications, shortcuts, glass look...). |
| Top bar and island | `TopBarWindow.cs`, `IslandWindow.cs`, `MainWindow.TopBar.cs`, `MainWindow.Island.cs` | Widgets in a bar at the screen edge, and the pill with clock and player. |
| Start launcher | `StartMenuWindow.xaml(.cs)`, `AppGrid.cs`, `Services/AppCatalog.cs` | The Start menu: search, pinned grid, all apps, recent apps. |
| Alt+Tab switcher | `AltTabSwitcher.cs`, `FlipOverlay.cs`, `AltTabGrid.cs`, `MainWindow.AltTab.cs` | Low-level keyboard hook plus the Flip 3D, Cover Flow, Carousel and Grid overlays. `AltTabSwitcher.Enumerate/Order` decide which windows are listed. |
| Settings | `SettingsWindow.xaml(.cs)`, `SettingsWindow.DockFeatures.cs`, `AppOptionsPanel.cs` | Appearance, widgets, Alt+Tab, language and more. |
| File operations | `Files/` | Copy, move and Recycle Bin delete through Windows (`FileOperations.cs`), used by folder stacks and voice memos. |

## Widgets

- **Dock widgets** live in `Widgets/` (one class per widget: clock, weather, battery, media, USB eject, network drives...). `WidgetBar.cs` hosts them next to the icons. Their ids are in `Models/WidgetSettings.cs` (`WidgetIds`).
- **Desktop widgets** (cards on the wallpaper) live in `DesktopWidgets/`. `DeskCatalog.cs` lists every kind with its names (Turkish, English, Arabic) and sizes; the visuals are in `DesktopWidgets/Kinds/`.
- To add a widget: create the class, give it an id, register it in the catalog or widget list, add its texts to every language file.

## Services

`Services/` holds the logic that has no window of its own: theme and glass (`ThemeManager.cs`, `ThemeStyles.cs`), weather, prayer times, lyrics (`Lyrics.cs`, LRCLIB), settings storage and backup (`DockSettingsStore.cs`, `SettingsBackup.cs`), live wallpaper (`LiveWallpaper.cs`, WebView2), the phone link (`PhoneShare.cs`), GitHub download verification (`VerifiedGitHubUpdates.cs` and `ReleaseUpdate.cs`) and the Inno handoff (`InnoMigration.cs`), power saving, shortcut safety (`ShortcutPolicy.cs`) and Windows notifications (`Notifications/`).

Added in 1.1.8: sun and theme (`SunTimes.cs`, `SunTheme.cs`, `ThemeFile.cs`, `WallpaperAccent.cs`), per-app rules and groups (`AppRules.cs`, `Groups.cs`, `FolderStacks.cs`), wallpapers per virtual desktop and built-in scenes (`DesktopWallpapers.cs`, `Scenes.cs` with `Assets/Scenes/`), world cities (`WorldCities.cs`), screen text (`ScreenTextGrab.cs`), Bluetooth toast (`BluetoothWatcher.cs`), Control Center layout (`ControlCenterLayout.cs`) and modern icons (`BrandIconSet.cs`, `Assets/Data/brand-icons.json`).

Workspaces (`Workspaces.cs`, `MainWindow.Workspaces.cs`, `SettingsWindow.Workspaces.cs`) and plugins (`Plugins.cs`, `SettingsWindow.Plugins.cs`, `docs/PLUGIN_SDK.md`).

Win32 and COM calls are written with P/Invoke next to the feature that needs them.

## 1.1.9 additions
- `Services/Mcp/` the MCP server: `McpServer` (protocol and permissions), `McpTransport` (stdio bridge and the user-only named pipe), `McpHost` (the running app's side). See `docs/MCP.md`, ADR 0002.
- `Services/Ai/AskAi.cs`: the one AI client. Since 1.2.1 Mars uses it (`MarsSession.cs`, `MarsRingWindow.cs`, `MarsBoxWindow.cs`, `MarsChatWindow.cs`, `Services/Ai/MarsSpeech.cs`, `Services/Ai/LocalWhisper.cs`, `docs/wiki/mars.md`, ADR 0006).
- `Services/HotCornerEngine.cs`, `HotCornerHost.cs`; `DesktopsOverview.cs`; `Models/DockProfiles.cs`, `Services/DockProfileLogic.cs`, `DockProfileHost.cs`; `Services/AudioOutputs.cs`; `Services/MusicTint.cs`; `Services/KeyboardLayouts.cs`.
- Left out: phone bridge (ADR 0003), global menu bar (`docs/wiki/global-menu-spike.md`).

## Text and languages

`Services/UiText.cs` holds the English texts. Every other language, Turkish and Arabic included, is `Assets/Lang/<code>.json` (i18next JSON v4, read by Weblate), which falls back to English; `tools/en_keys.json` is the English base of those files. The languages are the `[Language]` lines on `AppLanguage` (code, own name, right-to-left flag); every right-to-left language mirrors the layout. Counts go through `UiText.Plural`, which uses the CLDR rules in `Services/PluralRules.cs`. `tools/translate.py` makes machine-translated drafts.

## Tests

The app tests itself: `Dockhaven.exe --check report.txt` runs the `Checks.*.cs` files against the real windows, keyboard hook, display changes and settings, then writes `PASS ...` lines and ends with `PASS all checks`. The unit tests are in `Tests/Dockhaven.Tests.csproj`: about 2,500 `[Fact]` and `[Theory]` methods in 271 files. The full suite ran 3,954 tests at the wave 3 check (see `docs/release-1.2.1-notes.md`). Pure logic such as `AltTabSwitcher.Order`, `Lyrics` and `CalcEngine` is covered there.


## Shared parts added in 1.2.1
- `Services/InputHooks.cs`: the one keyboard and mouse hook. See `docs/wiki/input-hooks.md`.
- `Services/WindowEvents.cs` and `Services/WindowMover.cs`: the shared window hooks and the window mover, with its order and journal. See `docs/wiki/window-events-and-mover.md`.
- `Services/SessionPause.cs`: true while the session is locked or disconnected, so busy timers skip their work. See `docs/wiki/ui-watchdog.md`.
- `Services/ShortcutActions.cs`: the one table of shortcut actions. See `docs/wiki/shortcuts.md`.
- `RegionPicker` in `Services/ScreenCapture.cs`: the area picker shared by screen capture, screen text and picture in picture. See `docs/wiki/screen-capture.md`.

## Packaging and releases

- `Properties/PublishProfiles/WindowsInstaller` publishes the self-contained single file that the setup carries. There is only the setup: no separate portable or framework-dependent download.
- `Recovery/Recovery.cs` is a tiny separate program that puts the Windows taskbar back.
- `tools/pack-velopack.ps1` packages the self-contained Windows build. Velopack replaces `current` on update. Its root launcher holds the sign-in target, and the separate `%LocalAppData%\Dockhaven` folder holds user data.
- `installer/Dockhaven.iss` builds the unchanged Inno upgrade bridge for 1.2.x.
- `.github/workflows/` builds on every push (`build.yml`), scans code with CodeQL, and publishes both installers together to GitHub Releases when a `v*` tag is pushed (`release.yml`).
