# Widget dashboard

**What it does.** A shortcut ("Widget Dashboard" in Settings, Shortcuts; no keys until recorded; full dock only) dims the pointer's display and shows every desktop widget above all windows. Esc, a click on the dim area, the shortcut again, another window or a lock closes it.

**Files.** `DesktopWidgets/DeskDashboardWindow.cs` (layout, card, window, the one-window holder), `DeskWidgetManager.ToggleDashboard`, the row `dashboard` in `Services/ShortcutActions.cs`, `Stopwatches` in `Services/Countdowns.cs`.

**Second views.** Each card builds its own `DeskWidget` on the saved `DeskItem`. Nothing is moved, resized or removed from here; a widget's own menu entries (right click, Shift+F10) work and are saved, and the desktop view is built again.

**What two views share.** Countdowns, the focus timer, the hubs; the stopwatch (`Stopwatches`, by item id); a note's text and a new task being typed (`DeskItem.Draft`, `DeskItem.Typed`). A new widget that keeps state or rings in its own instance must share it the same way; `IDeskHost.Mirror` is true in the dashboard, so only the desktop view rings.

**Layout.** On a widget's own display it stands where it is. From another display it keeps its relative place; cards that would cover each other move to a free spot or all shrink. Keyboard order is row by row, mirrored in right-to-left.

**Traps.**
- `FocusInput` of a desktop widget does nothing while the dashboard is open, or it would close it.
- The window stays open while a dialog it owns is in front.
- A test must not open a dashboard with every kind: attaching starts network and device readings.
