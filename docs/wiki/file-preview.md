# File preview

**What it does.** A window that shows one file: a picture, the start of a text, the first page of a PDF, or sound and video with a Play button. It came back in 1.2.1 from the removed Files app. Nothing in the dock opens it yet; other features do.

**Files.** `Files/FilePreviewWindow.cs`, `Files/FileKinds.cs` (kind by extension), `Checks.FilesPreview.cs`, `Tests/FilePreviewTests.cs`.

**Use it.** `FilePreviewWindow.Open(fullPath)`. The constructor takes a list of paths when the arrows should step through several files.

**Invariants.**
- A file whose bytes are elsewhere (network path, mapped drive, a link leading there, an online-only cloud file) is not touched before a click. `NeedsClick` looks only at the drive kind and at each folder's link target and attributes, from the drive down.
- Every file is hostile: 16,384 characters of text, 64 MB for a picture or PDF, 100 million pixels, decoded and rendered at 1,600 px at most. Device paths are refused.
- The window launches nothing.
- Sound and video are not opened before Play, and a file that begins like a playlist is refused (the Windows player follows the addresses in one).
- Closing cancels the read, closes the player and drops what was loaded.

**Traps.** In a test, create the `App` on a thread that never pumps its dispatcher: pumping it runs `App.OnStartup`, which starts the dock.
