# Number keys for dock items

**What it does.** Off at first. While the dock replaces the Windows taskbar, Win+1 to Win+9 open or switch to what stands at that place on the dock, as a click on the icon does. Win+Shift+number opens a new window of an app; a group, workspace, folder or web page just opens.

**Files.** `Services/DockNumberKeys.cs` (the key map, the hook user, which item has which number), `MainWindow.NumberKeys.cs` (when it listens, what a press opens), `SettingsWindow.NumberKeys.cs`, `Models/Features/NumberKeysSettings.cs`.

**Invariants.**
- A hook user exists only while the switch is on and the taskbar replacement session is active. With the taskbar kept, Win+number is Windows'. `ApplyNumberKeys` follows the session's start and stop and every settings change.
- Keys count by position (scan codes 2 to 10 without the extended flag), not by the character: a layout whose digits need Shift works, the number pad does not count.
- Numbered: pinned items and running apps in the order they stand, so a mirrored (right-to-left) dock counts from the right. Not numbered: separators, spacers, widgets, system buttons, recent apps.
- A number where nothing stands, Win+Ctrl, Win+Alt, a full-screen app, a locked session or a dark display: the key is left alone.
- A taken press takes its release. A mask key (0xE8) keeps both Start menus closed; when it cannot be sent, the key stays Windows'.
- A hidden dock comes up only for a group or folder card. A program opens without the minimize animation then.
- A restored backup does not switch it on (`SettingsBackup.HooksInput`).

**Traps.**
- `Places` is read on the hook thread. It follows the two dock lists while listening; anything else that hides an item from the dock must update it too.
- The shortcut sheet sees the same Windows key: a digit ends its hold ([shortcut-sheet.md](shortcut-sheet.md)).
- The numbers are the main dock's. The plain docks on other displays have no numbers of their own.
