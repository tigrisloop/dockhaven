# Desktop Shelves

**What it does.** Glass shelves on the desktop that hold shortcuts and live folder views, with both docks. Off until switched on in
Settings, Tools (the full dock's Settings window, as every feature place; the shelves stay when the compact dock is used).

**Files.** `DesktopWidgets/DeskShelfStore.cs` (the layout file `desktop-shelves.json`, a shelf's place on each display),
`Services/DeskShelfRules.cs` (what a folder view shows, what a drop means), `DesktopWidgets/DeskShelfHost.cs` (the shelves of the
running app: drops, menu entries, saving, pauses, displays), `DesktopWidgets/DeskShelfWindow.cs` (one shelf),
`DesktopWidgets/DeskShelfWatch.cs` (the watcher of a folder view), `DesktopWidgets/DeskGround.cs` (part of the desktop, shared
with the widgets), `App.DeskShelves.cs`, `SettingsWindow.DeskShelves.cs` (the switch and "New shelf"),
`Services/SettingsBackup.cs` (`Shelves`: what a backup holds of the layout). Tests: `Tests/DeskShelf*Tests.cs`.

**Invariants.**
- A shelf never moves, renames or deletes a file on its own. A rule only chooses what a shelf shows. Removing a shelf or a
  shortcut removes it from the layout only.
- A drop on a shelf adds shortcuts. A drop into a folder view is only ever a question (`ShelfDropKind.AskCopy` or `AskMove`);
  `FolderStacks.Drop` alone would move on the same drive without one. The drop answers `DeskShelfRules.Answer`, never "move":
  a program that hears "move" may delete its originals.
- A shortcut is what `ShortcutPolicy.Allowed` allows, so no script and no network path. A folder view is a local full path.
- A damaged layout is copied aside (`UnreadableFile`); one that cannot be read, or was just restored, is not saved over.
- Places are in DIPs from the top left of a display's work area, one per display. While a shelf's display is away it shows on
  the primary one; a move made then does not change where it lives.
- A folder view lists folders first, then the newest, at most `DeskShelfRules.MaxShown`. Listing opens no file. An
  online-only file (OneDrive) gets its icon from its name (`ShelfEntry.OnlineOnly`, `DeskShelfRules.OnlineOnly`).
- The window thread waits for no disk: folders are listed and checked, and watchers made, off it; a drag held over a shelf
  asks the disk nothing; on another drive than Windows' own an icon goes by the name, and the file is not asked.

**The keyboard.** A shelf never takes the focus by a click. The shortcut `shelves` (no keys until recorded) and the full
dock's menu, Desktop, bring the shelves in front (`DeskShelfHost.FocusShelves`): Tab and arrows go through the tiles, roll-up
and menu of one shelf and on to the next, Esc (or Alt+F4) gives the focus back, and losing the focus puts them back on the
desktop. Windows' refusal of the focus puts them back at once, or nothing would.

**Backups.** The layout file is in a backup (see [settings-and-backups.md](settings-and-backups.md)): without folder views,
shortcut paths without the user name. A shelves file that is not a layout is refused. A restore puts this PC's own folder views back into the shelves the backup has too; a
shelf the backup does not have is gone from the layout, its files are not. The switch is restored as the backup has it:
switching on only shows windows.

**The windows.**
- The app owns the host, not the main dock. While the setting is off the host reads, subscribes and makes nothing.
- The first start with no layout file makes one shelf. Later shelves come from a shelf's menu or Settings; when the last one
  is removed, only the "New shelf" button in Settings brings one back.
- The key of a display is `DisplayIdentity.Connected()`; where Windows gives none, the display's device name.
- `Moved` gets the full height, not the rolled-up one.
- A folder view is read off the window thread, only the newest answer counts, and it has one watcher that ends when the shelf is
  hidden, rolled up or removed, the session is locked or the display is off. A change seen while a full-screen app is in front
  waits. A disk that can be unplugged and a network drive are read but not watched. A watcher that fails is replaced by a new one.
- Before and after the question of a drop into a folder view, the folder must still be there: Windows' file engine would make it.
- Drag out of a shelf offers copy and link only, never move. The dock's own targets keep to what a drag allows: the Trash
  takes only a drag that allows a move (`MainWindow.TrashEffect`), a folder stack copies instead (`FolderStacks.Within`), a
  folder on the dock refuses (`DockItemDrop`). A new target that moves or deletes files must do the same.
- A message shows on the shelf itself, because the compact dock has no other place for it.

**Traps.**
- A watcher does not say that its own folder was renamed: the view is stale until "Refresh" or until it is watched again.
- While a folder is watched, Windows refuses to rename the folders above it.
- "Add shortcuts", "Add a folder view", the rule and the name open dialogs from a window that never takes the focus.
