# Number keys for dock items

**What it does.** Off at first. While the dock replaces the Windows taskbar, Win+1 to Win+9 open or switch to what stands at that place on the dock, as a click on the icon does. Win+Shift+number opens a new window of an app; a group, workspace, folder or web page just opens.

**Files.** `Services/DockNumberKeys.cs` (the key map, the hook user, which item has which number), `MainWindow.NumberKeys.cs` (when it listens, what a press opens), `SettingsWindow.NumberKeys.cs`, `Models/Features/NumberKeysSettings.cs`.

**Invariants.**
- A hook user exists only while the switch is on and the taskbar replacement session is active. With the taskbar kept, Win+number is Windows'. `ApplyNumberKeys` follows the session's start and stop and every settings change.
- Keys count by position (scan codes 2 to 10 without the extended flag), not by the character: a layout whose digits need Shift works, the number pad does not count.
- Numbered: pinned items and running apps in the order of the dock row's own flow, so Win+1 is the item the row begins with. The row is not mirrored in Arabic; if it ever is, the numbers go with it. Not numbered: separators, spacers, widgets, system buttons, recent apps.
- A number where nothing stands, Win+Ctrl, Win+Alt, a full-screen app, a locked session or a dark display: the key is left alone.
- The hook gets what has a number as one array (`DockNumberKeys.Targets`), so a press keeps the item that stood there, not the place: the window thread looks its button up again (`Find`). An item that left the dock meanwhile opens nothing.
- A taken press takes its repeats and its release, also after another tap of the Windows key and after the switch went off (no new press then; the hook goes with the release). Only a reset of the input session (`SessionPause`) forgets it.
- A mask key (0xE8) keeps both Start menus closed; when it cannot be sent, the key stays Windows'.
- A hidden dock comes up only for a group or folder card. A program opens without the minimize animation then.
- A restored backup does not switch it on (`SettingsBackup.HooksInput`).

**Traps.**
- `Targets` is read on the hook thread. It follows the two dock lists and the place of the running apps while switched on; anything else that hides or reorders an item on the dock must publish it too.
- A release lost without a session event (a Windows prompt for more rights while the digit is held) leaves the pair behind: the next press of that digit is kept once, without opening anything.
- The shortcut sheet sees the same Windows key: a digit ends its hold ([shortcut-sheet.md](shortcut-sheet.md)).
- The numbers are the main dock's. The plain docks on other displays have no numbers of their own.
