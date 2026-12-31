# Settings and backups

## Files
A backup holds eight files of the data folder (`SettingsBackup.Files`), each with its own saver:

| File | Saved by | When |
| --- | --- | --- |
| `settings.json` | `Preferences.Save` | at once |
| `feature-settings.json` | `DockSettingsStore.Save` | at once (some callers wait first, like the note card) |
| `desktop-widgets.json` | `DeskStore.Save` | 400 ms after a change, and when the desktop widgets close |
| `launchpad.json` | `LaunchStore.Save` | at once |
| `hidden-apps.json` | `HiddenApps.Set` | at once |
| `app-categories.json` | `AppCategories.Choose` | at once |
| `wallpaper-library.json` | `WallpaperLibrary.Save` | at once, and when the playlist moves on |
| `desktop-shelves.json` | `DeskShelfStore.Save` | 400 ms after a change, and when the shelves close or are switched off |

## What stays on this PC
- A backup leaves out private values (`SettingsBackup.Scrub`) and, in the last four files, paths that name a user (the
  profile folder travels as `%USERPROFILE%`; the user name inside a longer folder or file name counts too). Of the desktop
  shelves it never holds or takes a folder view (a folder path); a web address on a shelf goes as it is, and a shelves file
  that is not a layout stops the restore. A restore refuses
  scripts, command lines, MCP, Ask AI, the Mars provider, Quick Look (it hooks the keyboard) and the calendar link and recordings folder of a file.
  Excluded folders of file search are never taken from a backup, and the Mars address is not in one.
- A restore takes no network path from any file (`RefuseNetworkPaths`): every text value is checked, whatever its name, so a
  new setting needs no line there. Exempt are typed texts (`TypedText`) and device names such as `\\.\DISPLAY1`. A new typed
  text under another name, or a setting where a backup may bring a server's path, must be added there.
- Older releases (1.1.x) wrote to-dos, sticky note texts and more into backups. A value the lists take away as a whole is this
  PC's even when the backup carries one.
- None of that erases this PC's own value. `KeepLocal` puts the local file through the same export and restore cleaning and
  keeps whatever that would have taken away, so a key added to a list later is kept too. Do not add a second list for it.
- Entries of a list are matched by id (desktop widgets), else by target and name. A desktop widget that is not in the backup
  is gone, note text and all; the file as it was is in `backup-before-restore`.
- A settings record that is missing from a backup and holds a private value is made in `Keep` with only that value. One whose
  other fields have no defaults must start from them, as `Widgets` does.

## Files that cannot be read
`Services/UnreadableFile.cs`. A damaged file is copied to `<name>.bad` before defaults are used. A file that cannot be read
(locked, access denied) or copied is not saved over until Dockhaven starts again. A new loader of a settings file calls
`UnreadableFile.Keep`, and its saver asks `UnreadableFile.Holds`.

Code: `Services/SettingsBackup.cs` (export, import), `Services/RestoreAttempt.cs` (replace all or none, undo),
`Services/RestoredFiles.cs` (the save guard), `App.Restore.cs` (restart).

## Invariants
- Every file is checked before the first one is replaced. All new files are staged and all old ones copied first; if a
  replacement fails, the replaced files are put back and the ones the restore created are removed.
- "Checked" means read by the loader of its owner (`SettingsBackup.Loads`): a file that loader turns down refuses the backup.
  A new file in a backup needs a line there.
- The old files go to a folder of their own for each attempt below `backup-before-restore`. Nothing deletes those folders.
- A refused restart (the Windows taskbar could not be put back) undoes the restore, and the dock saves as before.
- If a file cannot be put back, the Settings window names the folder with the old files.
- Code that restores a set of files calls `SettingsBackup.Restore` (checks, cleans, replaces) and then restarts, or calls
  `Undo` on what it returns.
- After a restore has written its files, nothing in that process saves over them. The running dock still holds the old
  settings and saves them while it closes. Every saver in the table asks `RestoredFiles.Keeps` first.
- A file the backup does not hold is saved as before.
- A new file in a backup needs that check in its saver, a line in `Tests/RestoreThenCloseTests.cs` and one in
  `Tests/UnreadableFileTests.cs` (the tests fail until the lines are there).

## Traps
- Between the restore and the restart nothing saves the restored files, so a restore must end in a restart or an `Undo`.
- If Windows cannot start the dock again after it closed, a message says to open it by hand.

**Old files.** `Tests/SettingsMigrationTests.cs` loads files of 1.1.x and the files and backup 1.2.0 wrote (`Tests/SettingsSamples/1.2.0`, never edit them by hand).

## Settings sync folder (feature 45)

`Services/SettingsSync.cs`. One file, `Dockhaven sync.json`, in a folder the person picks. Off by default: no timer, no reading.
- **What travels** is named in `SettingsBackup.SyncFields` and `SyncedFiles`; what this PC keeps is beside it. A new settings
  field is named in one of the two, or `Tests/SettingsSyncTests.cs` fails. A field that is not named does not travel. Desktop
  widgets, shelves and wallpapers stay (tied to displays); the pins, their groups and workspaces stay while Smart Dock
  Profiles are on. Switches that hook (`DockHud`, `GenieEffectEnabled`) stay.
- **No user name travels**: the profile folder goes as `%USERPROFILE%`; a pin whose path names the user elsewhere is not
  sent, and stays when the folder is taken.
- **The state is dropped** (so the next look asks) when a restart is refused with no earlier state, and by
  `UnreadableFile.Keep`: defaults that follow a damaged file are never sent by themselves.
- **Three states**: this PC, the folder, and what both were when last brought together (`settings-sync.json`, hashes only).
  `Decide` answers nothing, send, take or ask. Only *send* happens by itself; *take* and *ask* wait for a click, as taking
  restarts the dock.
- **Taking** puts the shared fields into this PC's files and hands those to `SettingsBackup.Restore`, so every refusal and
  keep-local rule of a restore holds. Never a second restore path.
- A damaged, half-written or newer file (format or Dockhaven version) is neither taken nor written over. "Keep this PC" may
  replace a damaged one, and keeps it as `.old`. Conflict copies are named and left alone.
- Folder access runs off the UI thread with a time limit, one at a time (`OneAtATime`), every 5 minutes at most. The folder
  path is not in backups or the log.
