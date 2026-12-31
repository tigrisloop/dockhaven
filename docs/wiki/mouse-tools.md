# Mouse tools

**What it does.** Shaking the pointer or two taps of Ctrl make it large for a moment, typing hides it, a ring shows where a click lands, and the middle, back and forward buttons can each run an action of the shortcut table. All off by default; Settings, Tools.

**Files.** `Services/MouseTools.cs` (which tools run, the two hook users, the Windows side), `Services/ShakeDetector.cs`, `Services/CursorControl.cs` (hide, grow, the way back), `MouseHighlightOverlay.cs` (the ring), `Services/PowerToys.cs`, `SettingsWindow.MouseTools.cs`, `Models/Features/MouseToolsSettings.cs`; the pointer half of `Recovery/Recovery.cs`.

**Invariants.**
- The mouse hook runs only while a tool or a button needs it; the keyboard hook only for "Ctrl twice" and "hide while typing". A full-screen app, a lock or a dark display removes both.
- A full screen that no window event reported is found when a tool is about to act (pointer, button, ring). That first button press is lost to the game, with its release; nothing opens.
- While a tool that hides or grows the pointer is on, another desktop (UAC, Ctrl+Alt+Del) or a session switch puts the pointer back and makes the listener anew, so no lost key release stays held.
- `SetSystemCursor` outlives the program. `CursorControl` writes `pointer-changed.txt` before its first change and changes nothing if it cannot. The pointer is reloaded on exit, lock, switching off, at the next start and by Dockhaven Recovery.
- Only the press of an assigned button is kept (the host keeps its release). A press over one of Dockhaven's own windows passes, and so does one whose action this dock cannot run (Quick note, Dock keyboard, widget profiles while the full dock is not there).
- A restored backup brings no mouse tool: they hook input.
- While PowerToys runs with Find My Mouse or CursorHide on, the matching tool here rests. It is asked when the settings are applied or the page is shown, and again before the pointer is changed, at most every 5 s. `Services/PowerToys.cs` is the one place that looks for the process and reads its files.
- Recovery reloads the pointer before it asks the dock to end (a hung dock does not end), keeps the note, and reloads again afterwards.

**Using the ring elsewhere.** `new MouseHighlightOverlay()`, `Show(x, y, colour)` in screen pixels, `Dispose()`. It knows nothing of the mouse tools and is visible to screen recorders.

**Traps.**
- No test may reach `CursorControl.Win32.Hide`, `Enlarge` or `Reload`: stand in with `CursorControl.ISystem`. `Copy` and `Blank` only make pictures.
- `LoadCursor` returns the pointer as it is now. Reload before enlarging, or a hidden pointer grows into nothing.
- What a button opens can take the keyboard only because the hook sends a key press of its own first (`TakeFocus`), as the Windows key does.
- A window run as administrator keeps input from the hook; another window coming to the front shows a hidden pointer again.
- Full screen is asked from window events (another window in front, or the front one changing size) and again before the pointer is touched. It is never asked inside the hook.
