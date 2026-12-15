# Changelog

## Unreleased

## 1.1.8 (unreleased)

### Added
- Quick Search and the Start menu search every Windows Settings page, Control Panel item and Windows tool from one catalog, with names in 37 languages.
- Quick Search web keywords (`g`, `yt`, `w` and your own, in Settings, General).
- Lock, sleep, hibernate, sign out, restart, shut down and empty Recycle Bin in Quick Search and the Start menu (restart, shut down, sign out and empty bin ask first).
- Dock icons show the number of Windows notifications an app has waiting.
- Always on top in the dock icon menus.
- Keep awake (30 minutes, 1 or 2 hours, or until turned off; optional screen) in the dock menu and the Control Center.
- End process and drop-on-icon on the extra-display docks.

### Changed
- The live wallpaper switch applies at once; a missing WebView2 runtime is explained on the page.
- Updates work with UAC off or the built-in Administrator (same token, no rights gained), and failed updates say why.

### Removed
- The dock cat and its settings (old settings files still load).

### Security
- Notifications can no longer open `ms-msdt:`, `search-ms:`, `ms-appinstaller:`, remote Office or file links.
- Settings restore writes through a temporary file; two window leaks and the dock closing on a file error are fixed.
