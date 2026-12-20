# Changelog

## 1.2.0 (2026-12-17)

### Added
- Theme Studio with live preview, undo and a contrast check; 8 new themes.
- Tray icon rules (always, list only, only when it changes) and a search box in the tray card.
- Dock spacers and separators, and running-app mark styles (dot, line, glow, dots per window, none).
- Dock click actions for middle, Shift, Ctrl and Alt click.
- Ramadan mode with the iftar and imsak countdown, fasting day and a dua text (opt-in).
- Choose your own azan file (issue 14).
- Optional recent apps section on the dock (up to 3 closed programs).
- `tools/release-gate.ps1`, `tools/perf-probe.ps1`, `tools/add_strings.py`, `tools/subset_fonts.py` for developers.

### Changed after testing
- The per-app speaker badge was removed (Abbas: not wanted).
- Refined GoldenGate window controls and app icons, categorized menus and Settings, and removed Stage Mode, Voice Control, Radial Menu and notification replies.
- GoldenGate and GoldenGateDark follow the effective theme across the dock and app surfaces. The full-color app art is deduplicated and includes the Start icon, with Big Sur as a fallback and custom icons taking precedence. Unmatched app artwork uses transparent edges.
- Added a Shutdown widget, Cast and Project shortcuts, paired Bluetooth status, direct weather-city controls, and desktop-widget resizing. Updated dock clocks, brightness dragging, desktop music and lyrics, and glass Settings with a language dropdown and WallpapersWide links. Built-in generated wallpaper scenes were removed.
- The Start menu opens on all apps; Back shows the pinned ones.
- Recent apps can be removed one by one from the icon's right-click menu.
- Tests, the self-check and the performance probe run on their own data folder (`DOCKHAVEN_DATA`); before, they overwrote the real settings.

### Lighter
- Idle GPU about 0.35% (was 4%) and CPU 0.13%: the live dock glass no longer redraws when the screen under the dock did not change.
- Background work runs in efficiency mode; the whole program does while the PC is locked, the display is off or the battery saver is on.
- Smaller fonts and icon pictures; Windows' "Animation effects" off now stops the dock's animations.

### Changed
- The version is 1.2.0.
- The USB watcher no longer polls Windows management; the live wallpaper page is suspended while paused; island, hot corners and audio badges pause while the session is locked or the display is off; the azan file is 2 MB smaller.

### Fixed
- The test run no longer hangs in `TransferProgressTests` (the transfer list can be pointed at no window in tests).

### Left out
- Event-driven audio badges (they read every 4 seconds), free-text voice search, and the smaller-download and memory work planned for this release (see `docs/release-1.2.0-notes.md`).

## 1.1.9 (2026-12-16)

### Added
- Hot corners: move the pointer into a screen corner and hold to open the launcher, show the desktop, the overview, Quick Search, the desktops view, the radial menu or lock the PC. Off by default.
- A radial menu (Alt+Shift+R) with up to 8 items of your choice: actions, workspaces or pinned programs.
- A desktops overview that shows every virtual desktop and its windows, and switches desktops.
- Smart dock profiles: named sets of pins, chosen by hand or by display, Wi-Fi name or time of day.
- Per-display auto-hide for the docks on extra displays.
- An audio output switcher in the Control Center.
- A music-tinted dock: the accent follows the cover of the music that is playing.
- A keyboard layout widget, an Azkar widget (Quran text only), a Quick Search strip with the next prayer, and a low battery alert for laptops and Bluetooth devices.
- Dockhaven MCP server (`Dockhaven.exe --mcp`): lets an AI app such as Claude Desktop or Claude Code list apps and workspaces, pin an app, open a workspace or Quick Search. Off by default; every tool is off until switched on; the notification reader always asks. See `docs/MCP.md`.
- Ask AI about the window in front (Alt+Shift+A): you see the exact text, then click Send; your own API key or a local server such as Ollama. Off by default.

- Glass style Lens (off by default): the dock edges bend what is behind them, with colour split, a bright rim and sliders in Settings; Classic glass stays the default.

### Changed
- Restoring a backup no longer brings back MCP or Ask AI settings from the file.

### Left out
- Phone notifications, universal clipboard and Edge Beam (see `docs/adr/0003-phone-bridge.md`), the global menu bar (`docs/wiki/global-menu-spike.md`), icon progress bars and live scores.

## 1.1.8 (2026-12-16)

### Added
- Quick Search and the Start menu search every Windows Settings page, Control Panel item and Windows tool from one catalog, with names in 37 languages.
- Quick Search web keywords (`g`, `yt`, `w` and your own, in Settings, General).
- Lock, sleep, hibernate, sign out, restart, shut down and empty Recycle Bin in Quick Search and the Start menu (restart, shut down, sign out and empty bin ask first).
- Dock icons show the number of Windows notifications an app has waiting.
- Always on top in the dock icon menus.
- Keep awake (30 minutes, 1 or 2 hours, or until turned off; optional screen) in the dock menu and the Control Center.
- End process and drop-on-icon on the extra-display docks.
- Theme by sun (dark at night, light by day), theme files you can import and export, and an accent colour taken from the wallpaper.
- Per-app rules (display, maximize, hide from dock, auto-hide the dock in front), folder stacks, dock groups, a brightness widget and world clocks for any city.
- Copy text from the screen (Quick Search, optional Alt+Shift+T).
- A wallpaper (video, picture or one of ten built-in 3D scenes) for each virtual desktop.
- A toast with the battery level when a Bluetooth device connects; a Control Center you can rearrange, with a Bluetooth devices card.
- Workspaces: save the open windows with their places and open them again with one click from the dock, Start or Quick Search.
- Plugins (declarative JSON, off until you enable each one): extra Quick Search rows and a dock panel. See `docs/PLUGIN_SDK.md`.
- Optional closing animation for windows closed from the dock, and optional modern app icons (34 popular apps and sites).

### Changed
- The live wallpaper switch applies at once; a missing WebView2 runtime is explained on the page.
- Updates work with UAC off or the built-in Administrator (same token, no rights gained), and failed updates say why.

### Removed
- The dock cat and its settings (old settings files still load).

### Security
- Notifications can no longer open `ms-msdt:`, `search-ms:`, `ms-appinstaller:`, remote Office or file links.
- Settings restore writes through a temporary file; two window leaks and the dock closing on a file error are fixed.
