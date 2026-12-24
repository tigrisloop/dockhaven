# Window events and the window mover

**What it does.** `Services/WindowEvents.cs` is the one place that hears what windows do; `Services/WindowMover.cs` is the one place that
moves other programs' windows (`Services/NativeWindows.cs` holds its Windows calls).

**Events.** `WindowEvents.Shared.Listen(first, last, handler, ownProcess)` returns an `IDisposable`, or null when Windows refuses the hook.
Listeners of one range share one out-of-context hook; the last one to leave removes it. Object events come for top-level windows only
(destroy and hide always come). An error from the PC in one listener is logged and the others still hear the event.
Hearing through it: both window trackers, the remembered window places, the top bar's clean-desktop check, the opening effect and the
Foxmail alert. `WindowsToastHider` keeps its own hooks: Windows delivers events to the thread that set the hook, and it moves the pop-up
from a thread of its own while the interface thread is busy.

**Moving.** `Move(window, visibleFrame, source)` takes screen pixels of the visible frame and adds the invisible border. It skips hidden,
minimized, full-screen, elevated, hung, own and parked windows and windows on another virtual desktop, restores a maximized one first,
and tries at most three times.

**Order** (`MoveSource`, highest first): User, DisplayRestore, TabGroup, Tiling, StartPosition, SlideBack. A feature holds a window with
`Hold` while it owns it and calls `Release` after. A window in a move or resize loop counts as held by User. A window command or a
workspace that must not be undone by a feature holds User, or moves with `MoveSource.User`.

**Journal** (`window-places.txt` in the data folder). The old place is written before the first move; no write, no move. `PutBack(source)`
when a feature is switched off, `PutBackOnExit`, `RecoverAfterCrash` at start, and `RestoreWindows` in Dockhaven Recovery. A window that is
hidden, full screen, elevated or hung stays in the journal for later. What moves with `MoveSource.User` is forgotten, not put back.

**Traps.**
- `Recovery/Recovery.cs` reads the same journal and is built by the C# 5 compiler of Windows: change the format in both.
  `Tests/NativeWindowsTests.cs` builds it and checks that.
- Never use `Displays.MoveToDisplay` on another program's window: it makes it 1 by 1 pixel.
- `FirstTime(window, rule)` remembers a window by handle and program start time, so a rule is applied once, also after the window was
  on another virtual desktop. The per-app window rule of `WindowPlacement` does not use it yet.
