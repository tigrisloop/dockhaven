# Screen capture

**What it does.** Freezes every monitor as a picture and lets the person drag over the part wanted. "Copy text from the screen" and Mars use it; Capture Studio (item F30) captures an area, a window or a screen with it and opens its editor.

**Files.** `Services/ScreenCapture.cs` (the picker and the screen grab), `Services/ScreenTextGrab.cs` (reads the text of the chosen part), `Services/CaptureMarks.cs` (the marks, undo and redo, the pixels; no window), `CaptureEditorWindow.cs` (the editor).

**Using it.** `ScreenCapture.RegionAsync(hint, delayMs, use)`: `use` gets the chosen picture (frozen, in real pixels). The result is the default value when nothing was chosen or a selection is already open. Call it on the window thread. The last argument, `pick`, says what is chosen: nothing for a dragged part, `ScreenCapture.PickWindow`, `ScreenCapture.PickScreen` (the monitor under the pointer), or a made-up picture in tests.

**Starting Capture Studio.** `CaptureEditorWindow.Capture(kind, delayMs)`: three commands (Quick Search, Start) and three rows of the shortcut table, which have no keys until the person records some.

**The editor.** It shows `CaptureMarks.Render(capture, marks)` and nothing else, so what is seen is what is in the pixels. `Shown` is that picture. Features 32 and 33 use `CaptureMarks`: `Render` for a picture, `Draw` for arrows, highlights, steps and text on any surface (blur and cover are not drawn there, they change pixels).

**Invariants.**
- One selection at a time, for every caller, until `use` has finished.
- The capture code saves, logs and copies nothing; the picture stays in memory. Screen text copy never saves its picture.
- A normal copy of the screen (`BitBlt`), without a colored border.
- A window is cut out of the frozen screen: whatever lies on top of it is in the picture.
- Blur and cover change the pixels before anything is drawn, whatever their place in the list. Blur is blocks of 48 to 96 pixels in rounded colors, cover one dark color. Anything that keeps or shows a capture takes `Render`'s result, never the capture itself.
- The editor's picture is left to right in every language; a text mark runs the way of its first letter.
- An editor with marks asks before it closes. The question is posted after `Closing` returns, so an exit of Windows or Dockhaven is not held up.
- Closing lets the pictures go. Nothing of a capture is logged.
- The picker cancels on Esc, right click, or after 90 seconds.

**Traps.** No test may capture the screen: give `RegionAsync` its own `pick`, and give the editor a made-up picture. Do not show the editor in a test.

**Open.** Narrator is not told which window the window picker has highlighted.
