# Screen capture

**What it does.** Capture Studio (item F30) opens an editor for an area, a window, a monitor or a scrolling window. The frozen area picker also supplies pictures to "Copy text from the screen" and Mars.

**Files.** `Services/ScreenCapture.cs` runs the picker (also for picture in picture, `PickAreaAsync`, which asks only for the place) and takes screen frames. `Services/ScrollCapture.cs` settles frames and finds overlaps. `Services/ScrollCapture.Windows.cs` supplies the real window and wheel steps. `Services/ScreenTextGrab.cs` reads text from a chosen area. `Services/CaptureMarks.cs` applies annotations in memory. `CaptureEditorWindow.cs`, `Services/CaptureFile.cs` and `PinnedCaptureWindow.cs` handle editing, exporting and pinning.

**Starting Capture Studio.** `CaptureEditorWindow.Capture(kind, delayMs)` opens the editor from Quick Search, Start or a recorded shortcut. Capture shortcuts have no default keys. In the scrolling picker, click inside the content you want to scroll, or select the window with Tab and Enter to use its center. Esc stops the capture. The editor opens with the confirmed part. It scrolls vertically for tall images and supports Page Up and Page Down.

**Picking a region.** Call `ScreenCapture.RegionAsync(hint, delayMs, use)` on the window thread. The optional `pick` supplies the picture for a window, the monitor under the pointer or a stand-in in tests. The result is the default value when the picker is cancelled or a selection is already open.

**Invariants.**

- One selection at a time, for every caller, until `use` finishes.
- Stills are normal copies of the screen (`BitBlt)) without a colored border. A still window capture comes from the frozen desktop and can contain whatever covers that window; `ScreenCapture.WindowWarnings` puts that, or a window reaching past its display, in the editor's status line. The window list is read before the first display is copied and after each, so a window that comes, moves or goes meanwhile is said too.
- A chosen part gets pixels of its own (`ScreenCapture.Own`), so it does not keep the display's picture alive. Every picker window answers through `ScreenCapture.Choice`, so one closed by Alt+F4 ends the selection.
- Scrolling uses the visible part of the chosen window on the chosen monitor. It measures the viewport and compares its frames in physical pixels. Each wheel message targets the window or one of its children.
- The scrolling worker waits for settled frames and requires a unique, pixel-verified overlap. Fixed headers and footers appear once. If a scrollbar interferes, the match can exclude narrow strips along both vertical edges. Columns that stand still beside the scrolling content (a side pane) are excluded the same way, decided before the first join. Every later join checks that the excluded columns (but for the scrollbar's strip) are still the same, and stops with the sure part when not: blank space beside a side pane is not fixed. Whatever is excluded is cropped from the result.
- The picture is the child window under the clicked point when that one is at least 120 pixels each way (a file list, a document), else the visible window.
- Covered means (`ScrollCapture.Covered`): the visible bounds of another program's window are over the picture, disabled or not. A hit test skips disabled windows and can miss a small drawing, so it is not used for them, and a see-through window of another program refuses the capture too. Of Dockhaven's own windows only what takes a click counts (asked every 16 pixels), so see-through margins such as the dock's headroom do not. Click-through windows of other programs do not count; Dockhaven's own do, unless Windows leaves them out of screen copies, and the capture waits up to a second for the click ring to go. A thin strip of a dock that hides itself is cut off at the screen edge.
- A page counts as finished only after the window answered a sent message and stayed unchanged for one more round of about a second.
- The worker stops on Esc, session pause, focus loss, obstruction, window closure or changes to the viewport. It stops when a scroll has no effect, no overlap can be verified, or motion fails to settle. The maximum is 64 scroll steps, 16 million pixels and 16,000 pixels per dimension.
- `CaptureMarks.Render` applies blur and cover to the pixels before drawing other marks. Blur must not depend on where anything was inside the marked part: it is that part's one rounded average in a fixed pattern. A blur or cover needs 4 pixels both ways; a line is not added and the status line says so. Text marks are kept inside the picture, wrapped, and made smaller until they fit its height. The editor exports the resulting picture after committing pending text, and nothing while a mark is being drawn or when the marks could not be drawn. Saving prepares the flattened picture and the shortened undo history first (`CaptureMarks.Bake`), installs them only after the write worked, writes a `dockhaven-capture-*.partial` file first and removes abandoned ones in that folder. Saving again replaces its earlier PNG, and existing redactions cannot be undone after saving. Other annotations stay editable.
- Copy uses the clipboard only when requested. The editor can pin at most eight captures. Close them all with Shift+Esc from a pin or with the Close pinned captures command. The save folder stays out of backups and restore ignores it. Screen text copy never saves its picture.
- The editor's picture reads left to right in every language. Each annotation's text runs in the direction of its first letter.
- An editor asks before closing when its marks differ from what was last copied, saved or pinned. The question is posted after `Closing` returns, so it does not hold up an exit of Windows or Dockhaven.
- `AltTabSwitcher.KeepNoPicture` keeps the window switcher from copying a capture editor. Pins have no taskbar button and are not listed.
- Closing releases the editor or pin's picture. Captures, file names and capture errors stay out of logs.

**Testing.** Supply generated frames and scroll steps to the scrolling worker. Supply a test picker to `RegionAsync` and a generated picture to the editor. The live picker cancels on Esc, right click or after 90 seconds. Narrator hears the title of the highlighted window; choosing an area needs a mouse.

## Screenshot history (F32)

**What it does.** While its switch is on (off at first), a capture the person copies, saves or pins in Capture Studio is kept with the text Windows reads in it, and Quick Search finds it by that text (three rows at most, opened in the preview).

**Files.** `Services/CaptureHistory.cs` (store, reading, excluded apps, search source), `QuickSearch.Captures.cs` (the row), `SettingsWindow.CaptureHistory.cs` (switch, clear, language link). The pictures and `index.json` are in `capture-history` in the data folder.

**Invariants.**

- Only what left the editor is kept, with its marks in the pixels. A later copy, save or pin of the same capture removes the earlier version at once, so nothing stays without a later blur.
- Not kept when a window of a program on the clipboard widget's excluded list was anywhere in the captured area, also under another window, click-through, or inside a Store app's frame. A program that cannot be named counts as excluded while the list has a name, and so does an editor or pin of a capture that may not be kept. The windows are read around the freeze, never later.
- Never in a backup, log or report; a restore switches it on nowhere; Reset settings deletes it. Switching it off keeps the files until Clear.
- 100 captures or 200 MB, counted on disk. A damaged index is renamed to `index.json.damaged`; Clear removes it and the pictures.
- One lowest-priority background thread, only while there is something to write or read. Windows shrinks pictures over `OcrEngine.MaxImageDimension`, so larger ones are read in overlapping pieces, once per recognizer language in use (three at most). Without a language the text stays null and is read with a later capture.

- A picture Windows will not delete is listed in `delete.txt` and tried again after the next work and at the next start. Uninstalling deletes the history.

**Limits.** Screen text copy and automatic pictures never reach the history.
