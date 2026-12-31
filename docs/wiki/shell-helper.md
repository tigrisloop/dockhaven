# Icon and thumbnail helper (dockhaven-shell.exe)

Shell add-ons of other programs are loaded into whatever process asks for a file's icon or thumbnail. Dockhaven asks them in a
process of its own, so that an add-on that crashes or hangs costs that process and not the dock.

## Files
- `native/src/shell.rs`: the helper (a second binary of `native/`, no crates). The protocol is described at its top.
- `Services/ShellHelper.cs`: the other end.
- `tools/build-native.ps1`: builds it and writes its version resource (SignPath signs nothing without a product name and version).

## What goes through it
| Call | Caller |
|---|---|
| `SHGetFileInfo` (path, shell name, kind of file) | `ApplicationIconProvider.GetForFile` / `GetForKind`, `Icons.Get` |
| `IShellItemImageFactory` | `NotificationApps` (app icons), `NativeJumpListSession.ReadIcon`, `WallpaperProbe.ThumbnailAsync` |

## What stays in the dock's process
- `PrivateExtractIcons` / `ExtractIconEx`: they read icon resources out of a file and run no add-on.
- `SHGetStockIconInfo`: the generic icon.
- Preview handlers: none are used. The preview window decodes with WIC and `Windows.Data.Pdf` itself, so an image codec of
  another program would still run in the dock.
- Video properties (`WallpaperProbe.ReadAsync`), file operations and file dialogs can load other add-ons; not moved.

## Invariants
- Started on the first request; exits after 60 s without one, and at once when its input closes. It always ends with
  `TerminateProcess` on itself, so that an add-on's closing code cannot keep it alive, and its pipes are not inheritable.
- One request at a time, 5 s each (30 s for video pictures, which have a helper of their own so that icons do not wait).
  The window thread has its own helper, so it never waits behind a request of another thread.
- After a crash, a hang or a reply that makes no sense the process is killed, `TrySend` says false and that file is not
  asked about for 10 minutes. After two such failures in a row, or a helper that does not start, nothing is asked for 60 s.
  There is no fallback to reading a file in-process.
- A failure gives a stand-in (Windows' generic icon, `ShellHelper.IsStandIn`). A caller puts a picture of its own before it
  (brand icon, glyph, letter, bell, the task's icon resource) and never keeps it; the dock asks again for its items.
  A new cache of icons must do the same.
- Every length is checked on both sides. Pictures are premultiplied BGRA, at most 1024 x 1024.
- It must stay beside `Dockhaven.exe`: `ExcludeFromSingleFile`, the installer's file list, the release signing list and
  `pack-velopack.ps1` name it.

## Traps
- A missing helper means generic icons everywhere (a line in the log says so).
- It is a second process: `tools/perf-probe.ps1` measures `Dockhaven.exe` only.
