# Desktop Shelves

**What it does.** Glass shelves on the desktop that hold shortcuts and live folder views. Built in three steps (ticket F26):
the rules, layout file and drop decisions are in; the shelf window and the Settings page with backups are not yet.

**Files.** `DesktopWidgets/DeskShelfStore.cs` (the layout file `desktop-shelves.json`, a shelf's place on each display),
`Services/DeskShelfRules.cs` (what a folder view shows, what a drop means). Tests: `Tests/DeskShelf*Tests.cs`.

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

**For the window.**
- The key of a display is `DisplayIdentity.Connected()`; where Windows gives none, use the display's device name.
- Give `Moved` the full height, not the rolled-up one.
- Call `DeskShelfRules.Read` off the window thread.
- Drag out of a shelf offers copy and link only, never move.
- A folder view's watcher ends when the shelf is hidden, rolled up or removed.
