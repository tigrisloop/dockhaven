# Storage (item 42)

**What it does.** A window with the largest folders, Downloads files not changed for 90 days, temporary files older than a day and the Recycle Bin. Opened from the Tools menu (`DockUtilities.AddTo`) and the desktop Disk widget's menu. No setting, and nothing runs while the window is closed.

**Files.** `Services/StorageScan.cs` (walk, rules, check before deleting, bin calls), `StorageWindow.cs`, `Tests/StorageScanTests.cs`, `Tests/StorageWindowTests.cs`.

**Invariants.**
- Files go only through `StorageScan.Recycle`: each is checked again right before (still below its folder, no link on the way, same size and write time, not cloud-only, not in use, shorter than 260, on a fixed drive with a bin). Folders are never deleted, and this delete alone passes `FOF_NO_CONNECTED_ELEMENTS`, so a ticked page leaves its `_files` folder.
- Cloud-only attributes are looked at before anything opens a file. Junctions and symbolic links are never followed.
- `SafeCleanRoot` refuses a drive root, a network folder and any folder that holds the profile, its documents or Windows.
- No file or folder name reaches a log. That is why opening a folder does not use `Ui.Open`.
- `StorageScan.Folders` is the one folder-size method (path in, sizes out, cancellable), so it can be replaced.

**Limits.** At most 500 folders and 500 files per list are kept. Sizes are file sizes (compressed and sparse files by their space on disk); hard links count once per name. An online-only cloud folder is skipped whole. By design a scan goes on while the window is minimized or the PC is locked: the person started it, it has Stop, and it ends with the window.
