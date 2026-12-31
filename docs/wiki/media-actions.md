# Picture and video quick actions

**What it does.** One window for one picture or video: resize, convert, compress, drop the photo details, trim. It saves a new file next to the original; the original is replaced only when the person ticks it.

**Files.** `MediaActionsWindow.cs`, `MainWindow.MediaActions.cs`, `Services/MediaOutput.cs` (names, writing, replacing), `Services/ImageActions.cs`, `Services/VideoActions.cs`, `Tests/MediaActionsTests.cs`, `Tests/MediaActionsWindowTests.cs`.

**Opened from.** The menu of a pinned picture or video, and the button in the [file preview](file-preview.md), which is also Quick Look's window. `MediaActionsWindow.Open(path)` is the one way in. No setting: nothing runs until asked.

**Invariants.**
- The result is written completely to `name.<8 hex>.partial.ext` in the same folder, then moved. A failure or cancel removes it and leaves the original. Every job runs inside `FileOperations.Tracked`.
- Replace: the new file gets a free name, then the original goes to the Recycle Bin, then the new file takes its name (same kind only). The new file is removed only while the original is still there.
- Every picture is decoded, turned upright and encoded anew with no metadata. The preview's byte and pixel caps hold. Videos have no size cap.
- A picture with several frames or pages gives its first one only and is never replaced.
- Only the kinds Windows lists as encoders are offered. See-through parts turn white in kinds other than PNG and TIFF.

**Traps (Windows behaviour, found by probe).**
- `MediaClip` keeps what it first read of a path, also after the file there was replaced. Read size and length through the file's video properties.
- A video stored lying down: the transcoder takes the profile's size as stored, a composition takes it as seen.
- `Cancel` on an encoding waits for a running progress report to return: never cancel from inside one.

**Open.** The encoders run at the priority Windows gives them. Quitting Dockhaven during a job can leave the `.partial` file. Whether a converted video keeps its place or camera details is not checked, and nothing says it is removed.
