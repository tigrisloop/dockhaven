# Shortcut sheet

**What it does.** Off at first. Hold the Windows key (or the right Ctrl key) for 0.6 s: a sheet lists the menu shortcuts of the app in front and Dockhaven's own shortcuts, with a search box. Letting go closes it, unless the person clicked in it. A shortcut of its own (Settings, Keyboard, no keys until recorded) opens it with the keyboard in the box.

**Files.** `Services/HoldKeyDetector.cs` (pure state machine: keys and a clock), `Services/ShortcutSheetHost.cs` (hook, timer, mask of the release), `ShortcutSheetWindow.cs` (the lists, the search), `App.ShortcutSheet.cs`, `SettingsWindow.ShortcutSheet.cs`, `Models/Features/ShortcutSheetSettings.cs`.

**Invariants.**
- Off: no hook, no thread, no timer. On: one keyboard user of [input hooks](input-hooks.md); a timer only after a press of the hold key; the 250 ms look at the key only while a held sheet is open and not clicked in.
- No press is ever swallowed. The only swallowed release is that of a Windows key that showed the sheet: a mask key and the release are sent instead. When sending fails the release passes, so the key never stays down.
- `WindowsStartKey` sees that release too, so it asks `TookWindowsKey`. The answer holds until the next hold begins, so the order of the two hook users does not matter.
- A release can get lost (lock, Windows prompt, remote desktop). A press of a key that was not down starts over, and a key that is no longer down when the time is up shows nothing.
- No sheet while a mouse button is held, a full-screen app runs, the session is locked, the display is off or another overlay is open.
- The app's commands come from `MenuSearch.Read` off the UI thread, with its limits; only commands that show a shortcut are listed. Elevated, hung and menu-less windows are said in one line.
- A restored backup does not switch it on (`SettingsBackup.HooksInput`).

**Traps.**
- Dockhaven's rows are the ones `ShortcutActions.Resolve` calls active, minus the keys of the Mars box and the keys Windows or FancyZones kept.
- The held sheet does not activate, so Esc pressed while holding goes to the app; it counts as another key and closes the sheet.
- While the Windows key is held every letter is a Windows shortcut, so typing to search needs a click first (or the sheet's own shortcut).
