# Window events and the window mover

**What it does.** `Services/WindowEvents.cs` is the one place that hears what windows do; `Services/WindowMover.cs` is the one place that
moves other programs' windows (`Services/NativeWindows.cs` holds its Windows calls).

**Events.** `WindowEvents.Shared.Listen(first, last, handler, ownProcess)` returns an `IDisposable`, or null when Windows refuses the hook.
Listeners of one range share one out-of-context hook; the last one to leave removes it. Object events come for top-level windows only
(destroy and hide always come). An error from the PC in one listener is logged and the others still hear the event.
Hearing through it: both window trackers, the remembered window places, the top bar's clean-desktop check, the opening effect, the
Foxmail alert and what is behind the dock (below). `WindowsToastHider` keeps its own hooks: Windows delivers events to the thread that set the hook, and it moves the pop-up
from a thread of its own while the interface thread is busy.

**Behind the dock.** `Services/DockOverlap.cs` answers smart auto-hide and the grey glass of the main dock: it walks the window stack
from the top down to the first app window of the dock's display (issue 7). Above it, topmost, tool and owned windows are passed over
unless they reach the dock's place. Click-through and never-activate windows, the shell and Dockhaven's own windows are not seen:
full-screen overlays of these kinds are common and would keep the dock hidden for good. `DockAutoHideController` runs it when another
window comes to the front, and again when the window that gave the answer, or the one in front, moves, hides, closes, is cloaked or
minimized. It listens only while smart auto-hide or the glass uses the answer, and looks at nothing while the dock is hidden or the
session is locked (asked when the look is made: a full-screen app's last events arrive before the dock is back).
`docs/tester-sheet-issue-7.md` has the hand test.

**Attention bounce** (off at first, Settings, Appearance). `Services/TaskbarFlashWatcher.cs` hears `HSHELL_FLASH` through
`RegisterShellHookWindow` on a window of its own that is never shown; `App.Attention.cs` starts and stops it. A request is every flash
of one window until it comes to the front or closes, and it is told once. It turns the tracker's alert dot on
(`NativeWindowTracker.Flagged`) and hops one icon on every dock: the app's pin, else a pinned group that holds it, else its running
icon (`MainWindow.Attention.cs`, `DockWindow.Attention.cs`). No hop on a hidden or collapsed dock, over a full-screen app, on a
locked session, or with animations off or the battery saver on. Microsoft says the shell hook is not meant for general use: when it
is refused, that is logged once, the switch says so and nothing else changes. Nothing about the flashing window is logged.

**Moving.** `Move(window, visibleFrame, source)` takes screen pixels of the visible frame and adds the invisible border. It skips hidden,
minimized, full-screen, elevated, hung, own and parked windows and windows on another virtual desktop, restores a maximized one first,
and tries at most three times. Full screen means a window without a title bar that covers its display: a tiled window as large as the
work area is not.

**Order** (`MoveSource`, highest first): User, Reveal, DisplayRestore, TabGroup, Tiling, StartPosition, SlideBack. A feature holds a window with
`Hold` while it owns it and calls `Release` after. A window in a move or resize loop counts as held by User. A window command or a
workspace that must not be undone by a feature holds User, or moves with `MoveSource.User`.

**Nothing waits for another program.** It may have stopped answering, and Windows calls it hung only after five seconds. It is asked
first (200 ms at most), moves are posted to it (done when it answers again), and `SetBounds` is true only when the change was seen and
the program answered after it. Putting many windows back stops after 1.5 seconds; the rest stays in the journal. While the Windows
session ends the exit path puts nothing back: the next start does it (the wallpaper click below is the exception).

**Journal** (`window-places.txt` in the data folder). The old place is written before the first move; no write, no move. After the move
the line also gets where the window was left, also when the program settled on a size of its own; not when the move was not seen and the
program does not answer. All places are screen pixels, the restore rectangle too. `PutBack(source)` when a feature is switched off, `PutBackOnExit`, `RecoverAfterCrash` at
start, and `RestoreWindows` in Dockhaven Recovery. A window that is hidden, full screen, elevated or hung stays in the journal for
later. What moves with `MoveSource.User` is forgotten, not put back, and a window that is no longer where the mover left it, or is
maximized now, stays where it is. A saved place that no display shows goes to the middle of the primary one. The window that had the
focus gets it back (maximizing a window takes it).

**Traps.**
- `Recovery/Recovery.cs` reads the same journal, has its own copy of the "still on a display" rule, and is built by the C# 5 compiler of
  Windows: change both. `Tests/NativeWindowsTests.cs` builds it and checks that.
- Windows gives and takes a window's restore rectangle (`WINDOWPLACEMENT.rcNormalPosition`) in workspace coordinates, counted from the
  top left of its display's work area, except for tool windows. It keeps the spot on the screen, so the number it reports changes when a
  bar on the top or left edge comes or goes. `NativeWindows` and `Recovery.cs` convert at both ends. With the taskbar at the bottom the
  two are the same, so a test on such a PC does not see a wrong sign.
- A posted move changes the window's rectangle before the program is done with it (another display scale: it resizes itself
  afterwards), and a ping does not wait for a posted move that has not started. So: first see the change, then ping.
- A test window on a thread of its own must be stuck with `Thread.Sleep`: a managed wait on an STA thread still takes what is sent and
  posted moves. Its first move takes over 150 ms.
- Never use `Displays.MoveToDisplay` on another program's window: it makes it 1 by 1 pixel.
- `FirstTime(window, rule)` remembers a window by handle and program start time, so a rule is applied once, also after the window was
  on another virtual desktop. The per-app window rule of `WindowPlacement` uses it, and only for a window that is not minimized: nothing is
  applied to a minimized one.

## Click the wallpaper to show the desktop

Off at first (Settings, Windows). `Services/DesktopReveal.cs` holds the rules and states and is tested without real windows;
`DesktopRevealWindows.cs` (mouse, hit test, window list, events) and `DesktopRevealPictures.cs` (the DWM thumbnails) do the rest, and
`App.DesktopReveal.cs` makes them only while the switch is on. `docs/tickets/1.2.1/F11.md` has the table of what happens while windows
are aside.

- Windows go aside with `MoveSource.Reveal` and are held, so no automatic feature drags one back. A window command (User) still moves
  one, and it then stays there.
- A maximized window is restored to stand aside and maximized again on the way back. A window another feature had moved goes back to
  where the click found it, not to the place before that feature: `PutBack(source, before)`.
- The desktop is asked at the press, not at the release: a click on a menu item or a close button uncovers it in between.
- The pictures are plain `HwndSource` windows, not WPF windows: placed in screen pixels, never activated. A per-pixel transparent
  window cannot show a DWM thumbnail, so each picture is a window of its own size instead of one large overlay.
- The strips stay covered by a picture that takes the click: a window slid to the left leaves its close button in sight. The picture of
  an always-on-top window is always-on-top itself. Read the window above the source before the picture's window exists: it can come up
  right there, and `SetWindowPos` after itself succeeds without showing anything.
- Windows moves and sizes windows itself when the displays change, which would read as a move by the person: `ForgetLeft` first.
- Asked whether the session may end, or closed by an installer, the windows go back at once (`PutBackNow`), before programs save the
  place at the edge.
- A switch to one of Dockhaven's own windows counts only when it has a taskbar button (`InAltTab`): the listener hears our own process.

## Window commands

`Services/WindowCommands.cs`: half, third, centre, almost maximize, next display, restore, maximize all and minimize others, from
Quick Search and from rows of the shortcut table. The geometry is a pure function of a display's work area (which already leaves out
what the docks reserve); the thirds follow the long side of the display, and the next display gets the same share of its work area.
`WindowCommandRunner` moves with `MoveSource.User`, so no feature undoes a command, and keeps where each window was before the first
one in memory only (until Restore, until the window closes or Dockhaven ends; a move by hand in between starts anew). Elevated,
full-screen and hung windows are left alone with a note; a window without a sizing border is moved but not stretched. The target is
`WindowCommands.Target(windowBehindKeys)`, asked before anything of Dockhaven's comes to the front: never the desktop or the taskbar.

**Traps of window commands.**
- A program with a smallest size takes the place but not the size: after a failed move the frame it kept is moved back inside the
  work area.
- A window without a sizing border goes to the next display in that display's scaling (its size times the two DPIs): the size from
  before would be forced back on it by the mover's second try, with the content drawn for the other scaling.
- Windows leaves a maximized window on its display whatever place it is given. Restore it first, then put it back.
- Minimizing a window takes the windows it owns along. "Minimize others" passes over every owner of the target, asked one by one
  (`GW_OWNER`): `GA_ROOTOWNER` names an owner for popup windows only, not for an owned form.

## Dockhaven's own windows stay up (MinimizeGuard)

`Services/MinimizeGuard.cs`: a surface that must not stay minimized calls `MinimizeGuard.Watch(this, putBack)` in its constructor. It
listens to that window's own messages only. Hidden stays hidden. Settings and dialogs are not watched. Never test it with Win+M or
"minimize all": `Checks.MinimizeAll.cs` minimizes Dockhaven's watched windows one by one.
