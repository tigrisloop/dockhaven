# Screen capture

**What it does.** Capture Studio (item F30) opens an editor for an area, a window, a monitor or a scrolling window. The frozen area picker also supplies pictures to "Copy text from the screen" and Mars.

**Files.** `Services/ScreenCapture.cs` runs the picker (also for picture in picture, `PickAreaAsync`, which asks only for the place) and takes screen frames. `Services/ScrollCapture.cs` settles frames and finds overlaps. `Services/ScrollCapture.Windows.cs` supplies the real window and wheel steps. `Services/ScreenTextGrab.cs` reads text from a chosen area. `Services/CaptureMarks.cs` applies annotations in memory. `CaptureEditorWindow.cs`, `Services/CaptureFile.cs` and `PinnedCaptureWindow.cs` handle editing, exporting and pinning.

**Starting Capture Studio.** `CaptureEditorWindow.Capture(kind, delayMs)` opens the editor from Quick Search, Start or a recorded shortcut. Capture shortcuts have no default keys. In the scrolling picker, click inside the content you want to scroll, or select the window with Tab and Enter to use its center. Esc stops the capture. The editor opens with the confirmed part. It scrolls vertically for tall images and supports Page Up and Page Down.

**Picking a region.** Call `ScreenCapture.RegionAsync(hint, delayMs, use)` on the window thread. The optional `pick` supplies the picture for a window, the monitor under the pointer or a stand-in in tests. The result is the default value when the picker is cancelled or a selection is already open.

**Invariants.**

- One selection at a time, for every caller, until `use` finishes.
- Stills are normal copies of the screen (`BitBlt)) without a colored border. A still window capture comes from the frozen desktop and can contain whatever covers that window; `ScreenCapture.WindowWarnings` puts that, or a window reaching past its display, in the editor's status line.
- A chosen part gets pixels of its own (`ScreenCapture.Own`), so it does not keep the display's picture alive. Every picker window answers through `ScreenCapture.Choice`, so one closed by Alt+F4 ends the selection.
- Scrolling uses the visible part of the chosen window on the chosen monitor. It measures the viewport and compares its frames in physical pixels. Each wheel message targets the window or one of its children.
- The scrolling worker waits for settled frames and requires a unique, pixel-verified overlap. Fixed headers and footers appear once. If a scrollbar interferes, the match can exclude narrow strips along both vertical edges. Columns that stand still beside the scrolling content (a side pane) are excluded the same way, decided before the first join. Whatever is excluded is cropped from the result.
- The picture is the child window under the clicked point when that one is at least 120 pixels each way (a file list, a document), else the visible window.
- Covered means: a window above takes a click somewhere inside the picture (`ScrollCapture.Covered` asks every 16 pixels), so see-through margins such as the dock's headroom do not count. Click-through windows of other programs do not count; Dockhaven's own do, unless Windows leaves them out of screen copies, and the capture waits up to a second for the click ring to go. A thin strip of a dock that hides itself is cut off at the screen edge.
- A page counts as finished only after the window answered a sent message and stayed unchanged for one more round.
- The worker stops on Esc, session pause, focus loss, obstruction, window closure or changes to the viewport. It stops when a scroll has no effect, no overlap can be verified, or motion fails to settle. The maximum is 64 scroll steps, 16 million pixels and 16,000 pixels per dimension.
- `CaptureMarks.Render` applies blur and cover to the pixels before drawing other marks. Blur must not depend on where anything was inside the marked part: it is that part's one rounded average in a fixed pattern. Text marks are kept inside the picture and wrapped. The editor exports the resulting picture after committing pending text, and nothing while a mark is being drawn or when the marks could not be drawn. Saving writes a `dockhaven-capture-*.partial` file first and removes abandoned ones in that folder. Saving again replaces its earlier PNG, and existing redactions cannot be undone after saving. Other annotations stay editable.
- Copy uses the clipboard only when requested. The editor can pin at most eight captures. Close them all with Shift+Esc from a pin or with the Close pinned captures command. The save folder stays out of backups and restore ignores it. Screen text copy never saves its picture.
- The editor's picture reads left to right in every language. Each annotation's text runs in the direction of its first letter.
- An editor asks before closing when its marks differ from what was last copied, saved or pinned. The question is posted after `Closing` returns, so it does not hold up an exit of Windows or Dockhaven.
- `AltTabSwitcher.KeepNoPicture` keeps the window switcher from copying a capture editor. Pins have no taskbar button and are not listed.
- Closing releases the editor or pin's picture. Captures, file names and capture errors stay out of logs.

**Testing.** Supply generated frames and scroll steps to the scrolling worker. Supply a test picker to `RegionAsync` and a generated picture to the editor. The live picker cancels on Esc, right click or after 90 seconds. Narrator hears the title of the highlighted window; choosing an area needs a mouse.
