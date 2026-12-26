# Screen capture

**What it does.** Freezes every monitor as a picture and lets the person drag over the part wanted. "Copy text from the screen" and Mars use it today; Capture Studio (item F30) builds on it.

**Files.** `Services/ScreenCapture.cs` (the picker and the screen grab), `Services/ScreenTextGrab.cs` (reads the text of the chosen part).

**Using it.** `ScreenCapture.RegionAsync(hint, delayMs, use)`: `use` gets the chosen picture (frozen, in real pixels). The result is the default value when nothing was chosen or a selection is already open. Call it on the window thread. The last argument, `pick`, replaces the real picker in tests.

**Invariants.**
- One selection at a time, for every caller, until `use` has finished.
- The capture code saves, logs and copies nothing; the picture stays in memory. Screen text copy never saves its picture.
- A normal copy of the screen (`BitBlt`), without a colored border.
- The picker cancels on Esc, right click, or after 90 seconds.

**Traps.** No test may capture the screen: give `RegionAsync` its own `pick`.
