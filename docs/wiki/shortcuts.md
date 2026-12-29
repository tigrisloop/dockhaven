# Global shortcuts

**What it does.** Every global shortcut is one row of one table. Settings, Keyboard lists them with record, conflict warning and Reset. Both docks have them.

**Files.** `Services/KeyChord.cs` (one shortcut: parse, show, refuse, warn), `Services/ShortcutActions.cs` (the table and who gets which keys), `Services/ShortcutHost.cs` (registers on a message-only window of the app), `Controls/ShortcutRecorderBox.cs` (the row), `SettingsWindow.Hotkeys.cs` (the page and the four older switch labels), `Models/Features/HotkeysSettings.cs` (what was recorded).

**Invariants.**
- With no `Hotkeys` record the keys and switches are exactly those of 1.2.0 (held by `ShortcutTableTests`).
- Recorded shortcuts are handed out before built-in ones. A built-in one that loses its keys says who has them.
- `HotkeysSettings` stores only what differs from the built-in keys; `""` means no shortcut.
- While a shortcut is being recorded, Dockhaven's own are released.
- Nothing polls and nothing hooks the keyboard: `RegisterHotKey` only.
- A row with `BoxKey` is a key of a small window (the Mars box): registered only between `ShortcutHost.OpenBox` and `CloseBox`, and delivered to that window. It keeps no other shortcut from the same keys: that one has them while the box is closed.

**Adding a shortcut.** Add a row in `ShortcutActions.Build` (id, name, default keys or null, what it runs). Its place in the list, registration, conflicts and backup follow. For a feature that can be off, give the row a `ShortcutSwitch` with `Gates: true`, or its keys are taken while the feature is off. Set `FullDockOnly` when the action needs the full dock. The row control alone is `new ShortcutRecorderBox(id, ...)`, for a page of its own (Mars). Show the keys beside a command with `ShortcutActions.Shown(id)` or `Tip(...)`, never as fixed text.

**PowerToys FancyZones.** A row with `YieldsToFancyZones` (the window commands) is not registered while FancyZones runs and its
own settings file says it uses those keys (`Services/FancyZones.cs`, read only); `ShortcutHost.LeftToFancyZones` names them for the
row's message and the Window commands place in Settings. It is looked for only when such a row has keys, at each `Sync`.

**Traps.**
- A FancyZones started after the shortcuts were registered is noticed at the next `Sync` (a settings change, or opening the Windows
  tab), not by itself: nothing polls.
- Start (a tap on the Windows key) and Alt+Tab (held down) are not `RegisterHotKey` shortcuts. Their switches stay; the recorded shortcut is an extra one, and for Alt+Tab it opens the search list of the open windows.
- Show desktop posts a message to Explorer's taskbar (undocumented), because Win+D typed while the shortcut's keys are held is another shortcut. The shell's `ToggleDesktop` would find Dockhaven's hidden tray window first.
- The page is in the full dock's Settings. A compact dock has the shortcuts but no place to record them.
- A switch must react to `Checked`/`Unchecked`, not `Click`: a screen reader flips it without a click.
- A window hears a key before the focused control does (`PreviewKeyDown` tunnels). A window that closes on Esc must leave it to a recorder that is listening (`SettingsWindow.CloseOnEsc`; the recorder's button carries its row in `Tag`).
- The recorded shortcut of the Start row opens Dockhaven Start also when the Windows key is set to Windows' Start: `OpenKeyboardStart(dockhaven: true)`.
- A button or help text that names keys must follow a recording: no other settings change rebuilds it (the compact dock's All apps button, the island's help).

**Hot corners and Quick Note.** `Services/HotCornerHost.cs` samples the pointer (50 ms within 200 px of a corner that has an action, 200 ms elsewhere; off means no timer) and `Services/HotCornerEngine.cs` decides. A corner that has fired stays spent until the pointer leaves it. Quick Note (`quicknote`) is the one action that does not run at once from a corner: `Services/QuickNoteCorner.cs` lifts a tile that never takes focus, and a click adds a desktop note that stands in front until it loses the focus (`DeskWidgetWindow.TypeInFront`). The same row can have a shortcut, which skips the tile. It needs the full dock: the compact dock has no notes.
