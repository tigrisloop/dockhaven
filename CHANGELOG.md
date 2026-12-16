# Changelog

## Unreleased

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
