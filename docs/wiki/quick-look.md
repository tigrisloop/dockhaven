# Quick Look for Explorer

**What it does.** Space with a file selected in File Explorer or on the desktop opens the [file preview](file-preview.md). Space or Esc closes it. Off at first.

**Files.** `Services/QuickLookHost.cs` (hook, reading thread, the preview window, PowerToys), `Services/ExplorerSelection.cs` (the decisions and `IShellWindows`), `SettingsWindow.QuickLook.cs`, `Tests/QuickLook*.cs`.

**Path of one press.** The hook looks at the key in memory and queues; it never keeps a key from Windows. A thread of its own (single-threaded apartment) then checks the focus, asks Explorer for the selection and hands the paths to the window thread, which opens `FilePreviewWindow`.

**Invariants.**
- Only the file list counts: the focused control is `DirectUIHWND` or `SysListView32` right inside `SHELLDLL_DefView`, in `CabinetWClass`, `Progman` or `WorkerW`, with no caret and no menu. Rename, the boxes, the folder tree and file dialogs fail this.
- Windows 11 lists every tab with the same window handle: only the entry whose view holds the focus counts, and only when it is the one such entry.
- Nothing opens when in doubt: a failed call, an answer later than 2 seconds, or another window in front by then.
- Space is left alone with Shift, Ctrl, Alt or Win, when held (one press counts once), and within 1 second of a letter or digit (a name being typed to find a file).
- A second Space on the same selection closes the preview, on another selection it replaces it. On a button of the preview Space presses the button.
- Folders and things without a file path are left out; at most 100 files, the arrows step through them.
- PowerToys running with Peek and its Space option on: Dockhaven does nothing and Settings says why.
- Off: no hook, no thread. A restored backup does not switch it on.
- A network or online-only file loads after a click: that is the preview window's rule.

**Traps.**
- `IShellView` must be asked for its window under its own interface id: a query for `IOleWindow` fails across processes.
- The preview can take the keyboard only while the dock shares the input of the window in front (`AttachThreadInput`); a hung window is left alone.
- A reading still running after 10 seconds means a hung Explorer: its thread is left to end by itself and a new one, started by the window thread and not in the hook, asks.
- `Dispatcher.Invoke` runs ahead of queued work: a test that waits for the reading thread asks at `ContextIdle`.

**Open.** Not tried by hand: several tabs, renaming, the address and search boxes, the Home and Gallery pages, Windows 10.
