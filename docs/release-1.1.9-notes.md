# Dockhaven 1.1.9 release notes (work in progress)

Job: 20 features from "Dockhaven: 20 features - 2026-12-16" (job prompt "1.1.9 Update Plan"). Everything stays local: no push, no tag, no PR, no GitHub posts.

## Preflight result (2026-12-16)

- 1.1.8 is **already released and merged into `main`**: tag `v1.1.8`, `release/1.1.8` is an ancestor of `main` (both at `862e627`), `docs/test-report-1.1.8.md` exists, `git status` was clean.
- The five 1.1.8 phase branches (`fixes-update-wallpaper-search`, `security-and-bugs`, `features-quick`, `features-medium`, `features-large`) are **not** ancestors of `main` (history was rewritten before release; backup branch `backup/release-1.1.8-before-dump-removal` exists). Their content is in `main` (checked: `BluetoothBatteries.cs`, `VirtualDesktops.cs`, `PhoneShare.cs`, `SettingsCatalog.cs`, wiki pages). Per the job rule, 1.1.9 starts from `main`.
- Branch `release/1.1.9` was cut from `main` (`862e627`). First commit sets version 1.1.9 in `Dockhaven.csproj` and `installer/Dockhaven.iss`. README download link untouched.
- Repo-local git identity set to the one used by existing commits (tigrisloop noreply). Global git config untouched.
- 1.1.8 decisions still open that touch 1.1.9: see `docs/release-1.1.8-notes.md` "Decisions for Abbas" (items 2 and 3: unmerged branches `feat/alttab-quality`, `feat/network-drives`, `feat/usb-eject-autohide`, `feat/start-menu-modern` are still not merged and are not part of 1.1.9; `--check` drives real windows, so it only runs with an isolated settings folder).

## Tools

Not installed yet. Needs Bun/Node/Git Bash for gstack and a network fetch for the four repos; the job says to skip what is missing and use the method by hand. ISCC (Inno Setup) is **not installed** on this PC, so the installer build step will be skipped.

## Phase 0 audit

From reading the code at `e8b940c`. Island = `IslandWindow.cs` + `MainWindow.Island.cs`; top bar = `TopBarWindow.cs` + `MainWindow.TopBar.cs` (both exist, reuse them).

| # | Name | Status | Builds on 1.1.8? | Files | Plan |
|---|---|---|---|---|---|
| 1 | Liquid Glass lens | missing (no `ShaderEffect`; glass is `Services/Widgets/GlassLook.cs`, `ScreenGlass.cs`, `GlassQuality.cs`) | extends 1.1.8 glass work | MainWindow.DockGlass.cs, GlassQuality.cs | HLSL ShaderEffect + capture excluding own windows; ADR; Phase 2 |
| 2 | MCP server | missing | separate from plugin SDK (`Services/Plugins.cs`) | new Services/Mcp/*, App.xaml.cs (`--mcp`) | stdio JSON-RPC by hand; Phase 3 |
| 3 | Phone notifications + calls | missing | reuses PhoneShare pieces | Services/PhoneShare.cs (HTTP file shelf only) | spike + ADR; Phase 3 |
| 4 | Universal clipboard | missing | same bridge as 3 | new | Phase 3 |
| 5 | Ask AI about window | missing | none | new | Phase 3 |
| 6 | Per-display docks | partly (`DockWindow.cs` extra-display docks share one app list/size; `Services/DisplayIdentity.cs` gives stable IDs) | 1.1.8 scroll-to-cycle, drop-to-open | DockWindow.cs, Displays.cs, DockSettings.cs | per-display settings keyed by DisplayIdentity; Phase 2 |
| 7 | Device Battery Hub | partly (`DesktopWidgets/Kinds/DeviceBatteryWidget.cs`) | 1.1.8 Extra 1 (`Services/Widgets/BluetoothBatteries.cs`) | those + IslandWindow.cs | add laptop battery, phone slot, low alert; Phase 2 |
| 8 | Music-tinted dock | missing | 1.1.8 feature 9 (`Services/WallpaperAccent.cs`, `ThemeManager.cs`) | MediaSessions.cs (already reads media sessions) | Phase 1 |
| 9 | Azkar + verse widget | missing (prayer times exist: `PrayerSchedule.cs`, `PrayerTimes.cs`) | none | DesktopWidgets/Kinds | offline text, Phase 1 |
| 10 | Icon progress bars | missing | none | NativeWindowTracker.cs | needs supported API; likely left out; Phase 2 |
| 11 | Keyboard layout switcher | missing | none | TopBarWindow.cs | Phase 1 |
| 12 | Radial pie menu | missing (only `DockEffects` has "Radial" in a name) | 1.1.8 features 6, 14 (`WindowsCommands.cs`, `Workspaces.cs`) | new Overlays | Phase 2 |
| 13 | Desktops overview | missing | 1.1.8 feature 18 (`VirtualDesktops.cs`: only IsOnCurrent/CurrentId/Read) | VirtualDesktops.cs | Phase 2 |
| 14 | Global menu bar | missing | none | TopBarWindow.cs | spike; Phase 3 |
| 15 | Smart Dock Profiles | missing | 1.1.8 feature 13 (`AppRules.cs`) | new | Phase 2 |
| 16 | Hot corners | missing | none | new, Displays.cs | Phase 1 |
| 17 | Quick Search widgets strip | missing (weather: `Services/Widgets/WeatherService.cs`; media: `MediaSessions.cs`; prayer: `PrayerSchedule.cs`) | none | Overlays.cs, StartMenuWindow | Phase 1 |
| 18 | Edge Beam | missing | same bridge as 3 | new | Phase 3 |
| 19 | Audio output switcher | missing (`VolumeWatcher.cs` has IMMDevice, no IPolicyConfig; `AudioSessions.cs` = per-app volume) | none | ControlCenter.cs | undocumented IPolicyConfig; Phase 1 |
| 20 | Live scores widget | missing | none | new | needs no-account source; likely left out; Phase 2 |

## Decisions for Abbas

1. Phase branches of 1.1.8 are not ancestors of `main` (history rewritten before release). I started from `main`, which holds the released 1.1.8.
2. Inno Setup (ISCC) is not installed: no installer will be built here.
3. gstack/pstack/mattpocock skills not installed (network and Bun/Node needed); methods are followed by hand where possible.

## Release log

Entries are added per phase below.

### Phase 1 (branch v119-quick), in progress

**11 Keyboard layout switcher: built (widget).** New `KeyboardLayoutWidget` + `Services/KeyboardLayouts.cs`. Shows the layout of the window in front (EN, TR, ع), click = next layout, right-click = menu of all. Switching posts `WM_INPUTLANGCHANGEREQUEST` to the window in front (no key injection). Hidden while one layout is installed. Off by default for existing layouts (layout revision 9, `WidgetIds.AddedIn119`). Strings in tr/en/ar + 37 files. Verified: build 0 warnings, 1000 tests pass (kb tests: labels, wrap-around, one-layout), `check_lang.py` 0 problems. NOT tested: on screen (needs a second layout installed and a real session), Win+Space / Alt+Shift follow (polled every 400 ms). Manual: Settings > widgets > add "Keyboard layout"; switch with Win+Space and watch the label.

**16 Hot corners: engine only, not wired yet.** `Services/HotCornerEngine.cs` (dwell, fire-once-per-visit, blocked while dragging or full screen, per-display hit test) with 10 tests. Still to do: host timer, Settings page (per display, delay, action per corner), actions, `--check`.

Test host note: `dotnet test` sometimes does not exit (known from 1.1.8); I run it with `--blame-hang-timeout 240s`.
