# Settings and backups

## Files
A backup holds four files of the data folder (`SettingsBackup.Files`), each with its own saver:

| File | Saved by | When |
| --- | --- | --- |
| `settings.json` | `Preferences.Save` | at once |
| `feature-settings.json` | `DockSettingsStore.Save` | at once (some callers wait first, like the note card) |
| `desktop-widgets.json` | `DeskStore.Save` | 400 ms after a change, and when the desktop widgets close |
| `launchpad.json` | `LaunchStore.Save` | at once |

Code: `Services/SettingsBackup.cs` (export, import), `Services/RestoreAttempt.cs` (replace all or none, undo),
`Services/RestoredFiles.cs` (the save guard), `App.Restore.cs` (restart).

## Invariants
- Every file is checked before the first one is replaced. All new files are staged and all old ones copied first; if a
  replacement fails, the replaced files are put back and the ones the restore created are removed.
- The old files go to a folder of their own for each attempt below `backup-before-restore`. Nothing deletes those folders.
- A refused restart (the Windows taskbar could not be put back) undoes the restore, and the dock saves as before.
- If a file cannot be put back, the Settings window names the folder with the old files.
- Code that restores a set of files calls `SettingsBackup.Restore` (checks, cleans, replaces) and then restarts, or calls
  `Undo` on what it returns.
- After a restore has written its files, nothing in that process saves over them. The running dock still holds the old
  settings and saves them while it closes. Every saver in the table asks `RestoredFiles.Keeps` first.
- A file the backup does not hold is saved as before.
- A new file in a backup needs that check in its saver and a line in `Tests/RestoreThenCloseTests.cs` (the test fails
  until the line is there).

## Traps
- Between the restore and the restart nothing saves the restored files, so a restore must end in a restart or an `Undo`.
- If Windows cannot start the dock again after it closed, a message says to open it by hand.
