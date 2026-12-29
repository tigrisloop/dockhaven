# Windows and features added in 1.2.1

## Sub-features
All start off or unused. Settings places are listed in Services/FeaturePages.cs.

| Window or feature | How to get to it (user POV) | Page in docs/wiki |
|---|---|---|
| Mars ring, box, chat | set a provider, select text, Ctrl+Alt+Space | mars.md |
| Picture in picture | dock icon menu, or a recorded shortcut | picture-in-picture.md |
| Shortcut sheet | switch on, then hold the Windows key or right Ctrl | shortcut-sheet.md |
| Quick Look and file preview | switch on, then Space on a file in Explorer or on the desktop | quick-look.md, file-preview.md |
| Island with live cards | Settings, Widgets; Alt+Shift+D then I | island.md |
| Rounded screen corners | Settings, Appearance | screen-corners.md |
| Desktop shelves | Settings, Tools; dock menu under Desktop | desktop-shelves.md |
| Mouse finder and click rings | Settings, Tools | mouse-tools.md |
| Capture editor, pinned captures | Quick Search "capture area", "capture window", "capture screen", "scrolling capture" | screen-capture.md |
| Tiling layouts | switch on in Settings, Windows, and its shortcuts | window-events-and-mover.md |
| Window commands, slide back, wallpaper click, display restore, window rules | Quick Search and Settings, Windows | window-events-and-mover.md |
| Project button (display mode) | Control Center; goes back by itself after 15 seconds | display-mode.md |
| Holidays, battery health | the calendar; the battery card | holidays.md, battery-health.md |

## Driving it with run-check.ps1
No mode opens these windows, apart from the file preview (full suite or `-Mode compatibility`) and the rounded corners (`-Mode minimize`). Drive the rest by hand on the published build and record what was seen; the automated tests render their views off screen only.

## Gotchas
Capture editor and pinned captures, tiling and shelves came last (F30, F23, F26): check the build holds them. Keyboard and mouse features install hooks, window features move real windows, and Project changes the display setup: ask the person at the PC first.
