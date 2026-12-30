# App updates (WinGet)

**What it does.** Dock menu, Tools > App updates (also Settings, Tools): lists what `winget upgrade` offers, updates the ticked apps or all, shows "3 of 8", can stop after the running app. An opt-in weekly check only says how many apps have updates.

**Files.** `Services/WinGetUpdates.cs` (table reader, arguments, running WinGet, `WinGetWeekly`), `AppUpdatesWindow.cs`, `App.AppUpdates.cs` (the weekly check), `SettingsWindow.AppUpdates.cs`, `Models/Features/AppUpdatesSettings.cs`.

**Invariants.**
- WinGet is started by its full path (`%LOCALAPPDATA%\Microsoft\WindowsApps\winget.exe`), each argument on its own. An id or source that fails the pattern is never passed on.
- Never as administrator: when the dock is elevated nothing is started. An installer's own prompt is the question.
- Nothing is installed before the list was shown and answered with yes. An "accept agreements" argument is only added after a yes to the shown terms.
- An install is run with no cancel token: a running installer is never ended.
- Installs run inside `FileOperations.Tracked`, so an automatic dock update waits.
- `tigrisloop.Dockhaven` is left out. Apps in WinGet's "require explicit targeting" table are updated only when ticked. WinGet prints no header for an empty first table, so a table with a sentence right above its header counts as that one.
- The weekly check has a timer only while it is on, and a restored backup never switches it on. A failed one is tried again after a day.
- A running batch is never dropped silently: closing the window says why it stays, and `ExitDock` asks.

**Traps.**
- WinGet has no JSON output. A row is read from the right (the new version has a digit, a source starts with a letter), so header spacing and language do not matter.
- Progress is drawn with `\r` and block characters in the same output.
- A test must give the window its own `run`: the default one starts the real WinGet.
