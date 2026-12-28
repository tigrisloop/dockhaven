# Screen capture

**What it does.** Capture Studio (item F30) opens an editor for an area, a window, a monitor or a scrolling window. The frozen area picker also supplies pictures to "Copy text from the screen" and Mars.

**Files.** `Services/ScreenCapture.cs` runs the picker and takes screen frames. `Services/ScrollCapture.cs` settles frames and finds overlaps. `Services/ScrollCapture.Windows.cs` supplies the real window and wheel steps. `Services/ScreenTextGrab.cs` reads text from a chosen area. `Services/CaptureMarks.cs` applies annotations in memory. `CaptureEditorWindow.cs`, `Services/CaptureFile.cs` and `PinnedCaptureWindow.cs` handle editing, exporting and pinning.

**Starting Capture Studio.** `CaptureEditorWindow.Capture(kind, delayMs)` opens the editor from Quick Search, Start or a recorded shortcut. Capture shortcuts have no default keys. In the scrolling picker, click inside the content you want to scroll, or select the window with Tab and Enter to use its center. Esc stops the capture. The editor opens with the confirmed part. It scrolls vertically for tall images and supports Page Up and Page Down.

**Picking a region.** Call `ScreenCapture.RegionAsync(hint, delayMs, use)` on the window thread. The optional `pick` supplies the picture for a window, the monitor under the pointer or a stand-in in tests. The result is the default value when the picker is cancelled or a selection is already open.

**Invariants.**

- One selection at a time, for every caller, until `use` finishes.
- Stills are normal copies of the screen (`BitBlt)) without a colored border. A still window capture comes from the frozen desktop and can contain whatever covers that window.
- Scrolling uses the visible part of the chosen window on the chosen monitor. It measures the viewport and compares its frames in physical pixels. Each wheel message targets the window or one of its children.
- The scrolling worker waits for settled frames and requires a unique, pixel-verified overlap. Fixed headers and footers appear once. If a scrollbar interferes, the match can exclude narrow strips along both vertical edges. Those strips are then cropped from the result.
- The worker stops on Esc, session pause, focus loss, obstruction, window closure or changes to the viewport. It stops when a scroll has no effect, no overlap can be verified, or motion fails to settle. The maximum is 64 scroll steps, 16 million pixels and 16,000 pixels per dimension.
- `CaptureMarks.Render` applies blur and cover to the pixels before drawing other marks. The editor exports the resulting picture after committing pending text. Saving again replaces its earlier PNG, and existing redactions cannot be undone after saving. Other annotations stay editable.
- Copy uses the clipboard only when requested. The editor can pin at most eight captures. Close them all with Shift+Esc from a pin or with the Close pinned captures command. The save folder stays out of backups and restore ignores it. Screen text copy never saves its picture.
- The editor's picture reads left to right in every language. Each annotation's text runs in the direction of its first letter.
- An editor with unsaved marks asks before closing. The question is posted after `Closing` returns, so it does not hold up an exit of Windows or Dockhaven.
- Closing releases the editor or pin's picture. Captures, file names and capture errors stay out of logs.

**Testing.** Supply generated frames and scroll steps to the scrolling worker. Supply a test picker to `RegionAsync` and a generated picture to the editor. The live picker cancels on Esc, right click or after 90 seconds. Narrator does not announce which window is highlighted.
