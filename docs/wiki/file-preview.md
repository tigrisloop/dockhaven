# File preview

**What it does.** A window that shows one file: a picture, the start of a text, the first page of a PDF, or sound and video with a Play button. It came back in 1.2.1 from the removed Files app. Quick Search opens it for a file result. [Quick Look](quick-look.md) opens it for the selection in Explorer.

**Files.** `Files/FilePreviewWindow.cs`, `Files/FileKinds.cs` (kind by extension), `Checks.FilesPreview.cs`, `Tests/FilePreviewTests.cs`.

**Use it.** `FilePreviewWindow.Open(fullPath)`. The constructor takes a list of paths when the arrows should step through several files.

**Invariants.**
- A file whose bytes are elsewhere (network path, mapped drive, a link leading there, an online-only cloud file) is not touched before a click. `NeedsClick` looks only at the drive kind and at each folder's link target and attributes, from the drive down. The opened file of a picture, text or PDF is judged again before it is read; sound and video are played by path.
- Every file is hostile: 16,384 characters of text, 64 MB for a picture or PDF, 100 million pixels, decoded and rendered at 1,600 px at most. Device paths are refused.
- A picture or video on a drive of this PC has a "Quick actions" button. It closes the preview first, so that nothing holds the file, then opens [the quick actions](media-actions.md).
- The window launches nothing. A caller may pass buttons (`actions`): they sit under the preview, the first has the keyboard
  focus and is what Ctrl+Enter does, and the window closes after one runs. A repeated (held) Enter is swallowed.
- Sound and video are not opened before Play. The player gets a file only if its first bytes are those of an offered format (`IsMediaData`, an allow list): the Windows player follows the addresses in a playlist, whatever the file is called. A new format needs its bytes there.
- The arrows step through files only when there is more than one and the focus is not in the text.
- Messages are polite live regions, the picture and the text carry the file name, and after a click the focus goes to what it loaded.
- A JPEG is turned by its EXIF orientation (3, 6, 8).
- Closing cancels the read, closes the player and drops what was loaded.

**Traps.** In a test, create the `App` on a thread that never pumps its dispatcher: pumping it runs `App.OnStartup`, which starts the dock.
