# Settings and backups

## Files
A backup holds four files of the data folder (`SettingsBackup.Files`), each with its own saver:

| File | Saved by | When |
| --- | --- | --- |
| `settings.json` | `Preferences.Save` | at once |
| `feature-settings.json` | `DockSettingsStore.Save` | at once (some callers wait first, like the note card) |
| `desktop-widgets.json` | `DeskStore.Save` | 400 ms after a change, and when the desktop widgets close |
| `launchpad.json` | `LaunchStore.Save` | at once |

Code: `Services/SettingsBackup.cs` (export, import), `Services/RestoredFiles.cs`.

## Invariants
- Every file is checked before the first one is replaced. The old files go to `backup-before-restore`.
- After a restore has written its files, nothing in that process saves over them. The running dock still holds the old
  settings and saves them while it closes. Every saver in the table asks `RestoredFiles.Keeps` first.
- A file the backup does not hold is saved as before.
- A new file in a backup needs that check in its saver and a line in `Tests/RestoreThenCloseTests.cs` (the test fails
  until the line is there).

## Traps
- If the restart after a restore is refused (the Windows taskbar could not be put back), the dock stays open and changes
  to the restored files are not written until the next start.
