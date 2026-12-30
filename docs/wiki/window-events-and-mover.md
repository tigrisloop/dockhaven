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
session is locked (asked when the look is made: a full-screen app's last events arrive before the dock is back). `CheckWindows`
asks this itself, since the dock also calls it at every change of the window in front.
`docs/tester-sheet-issue-7.md` has the hand test.

**Attention bounce** (off at first, Settings, Appearance). `Services/TaskbarFlashWatcher.cs` hears `HSHELL_FLASH` through
`RegisterShellHookWindow` on a window of its own that is never shown; `App.Attention.cs` starts and stops it. A request is every flash
of one window until it comes to the front or closes, and it is told once. It turns the tracker's alert dot on
(`NativeWindowTracker.Flagged`) and hops one icon on every dock: the app's pin, else a pinned group that holds it, else its running
icon (`MainWindow.Attention.cs`, `DockWindow.Attention.cs`). No hop on a hidden or collapsed dock, over a full-screen app (the
dock of a further display asks `App.FullScreenAppInFront` itself while the full dock is not there), on a
locked session, or with animations off or the battery saver on. Microsoft says the shell hook is not meant for general use: when it
is refused, that is logged once, the switch says so and nothing else changes. Nothing about the flashing window is logged.

**Moving.** `Move(window, visibleFrame, source)` takes screen pixels of the visible frame and adds the invisible border. It skips hidden,
minimized, full-screen, elevated, hung, own and parked windows and windows on another virtual desktop, restores a maximized one first,
and tries at most three times (`SlideBack` is different: below). Full screen means a window without a title bar that covers its display: a tiled window as large as the
work area is not.

**Order** (`MoveSource`, highest first): User, Reveal, DisplayRestore, TabGroup, Tiling, StartPosition, SlideBack. A feature holds a window with
`Hold` while it owns it and calls `Release` after. A window in a move or resize loop counts as held by User. A window command or a
workspace that must not be undone by a feature holds User, or moves with `MoveSource.User`.

**Nothing waits for another program.** It may have stopped answering, and Windows calls it hung only after five seconds. It is asked
first (200 ms at most), moves are posted to it (done when it answers again), and `SetBounds` is true only when the change was seen and
the program answered after it. A `SlideBack` move is not asked and not waited for: it is posted (`Post`) and
reported `Moved`, and a maximized window is `Skipped`. Putting many windows back stops after 1.5 seconds; the rest stays in the journal.
While the Windows session ends the exit path puts nothing back: the next start does it (the wallpaper click below is the exception).

**Queued is not back.** A put back is only posted, and a program may reject it. The mover reads the window once, without waiting
(`SeenBack`): it must show the place asked for, or at least have left where it was. Else the entry stays, with where the window was as
the place it was left, so that a later call asks again only if it is still there. `ForgetLeft` passes such an entry over. So an entry
often outlives an exit although its window arrives; the next start finds the window gone from there and drops the line. Recovery looks
for 200 ms and else keeps the line. `Has` stays true in the meantime. A feature that moves such a window again keeps the old place,
unless the window is neither where it was then nor where it was to go: then the person has moved it and its present place counts.

**Journal** (`window-places.txt` in the data folder). The old place is written before the first move; no write, no move.
Moves with `User` or `SlideBack` write none: there is nothing to put back. After the move
the line also gets where the window was left, also when the program settled on a size of its own; not when the move was not seen and the
program does not answer. All places are screen pixels, the restore rectangle too. `PutBack(source)` when a feature is switched off, `PutBackOnExit`, `RecoverAfterCrash` at
start, and `RestoreWindows` in Dockhaven Recovery. A window that is hidden, full screen, elevated or hung stays in the journal for
later. What moves with `MoveSource.User` is forgotten, not put back, also when the window is at that place already, and a window that is no longer where the mover left it, or is
maximized now, stays where it is. A saved place that no display shows goes to the middle of the primary one. The window that had the
focus gets it back (maximizing a window takes it).

**Traps.**
- Recovery takes no record that cannot be true (`CanBeTrue`, `PutLookBack`): no positive start time (0 is what a failed look-up
  reads), an unknown flag, movers or a last mover that do not exist (the last one must be among the movers), a number far outside
  a desktop, or a window rectangle without a size. Such a line is dropped.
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
- After a way back `DesktopReveal` looks three times, 300 ms apart, for windows that have not shown they are back, asking again each
  time. What still has not gets its strip again (not once the switch is off).
- A maximized window is restored to stand aside and maximized again on the way back. A window another feature had moved goes back to
  where the click found it, not to the place before that feature: `PutBack(source, before)`.
- The desktop is asked at the press, not at the release: a click on a menu item or a close button uncovers it in between.
- The pictures are plain `HwndSource` windows, not WPF windows: placed in screen pixels, never activated. A per-pixel transparent
  window cannot show a DWM thumbnail, so each picture is a window of its own size instead of one large overlay.
- The strips stay covered by a picture that takes the click: a window slid to the left leaves its close button in sight. The picture of
  an always-on-top window is always-on-top itself. The window above the source can close or
  change places while the picture is put after it, so `Picture.Show` looks again; and `SetWindowPos` after itself succeeds without
  showing anything, so showing is a call of its own.
- Windows moves and sizes windows itself when the displays change, which would read as a move by the person: `ForgetLeft` first.
- Asked whether the session may end, or closed by an installer, the windows go back at once (`PutBackNow`), before programs save the
  place at the edge.
- A switch to one of Dockhaven's own windows counts only when it has a taskbar button (`InAltTab`): the listener hears our own process.

## Keep windows inside the screen (slide back)

`Services/WindowSlideBack.cs`, off at first (Settings, Windows); `App.SlideBack.cs` starts and stops it. It hears the end of a move
and a window being shown. A drop waits 100 ms (Windows snaps after it), a new window 250 ms (its program may still place it). Then
`WindowSlideBack.Target`, a pure function, says where the visible frame belongs in the work area of the display that shows most of it,
or nothing: hidden, cloaked, minimized, maximized, full-screen, elevated, hung, parked, dragged, snapped (`IsWindowArranged`), own,
tool, never-activate and child windows, windows without a title bar or sizing border, windows on two displays (48 by 32 pixels on
each) and windows no display shows are left alone. "New" is `FirstTime`: what is visible at switch-on is not new.

A window that only a missing answer or cloaking keeps where it is (a program still loading) is looked at again after 0.5, 1 and
2 s, which are no slides. A window the open effect has made invisible (`GenieAnimator.Hides`) is looked at once it is shown.

The slide is a posted move through the mover about every 15 ms for 200 ms (one move when animations are off). The next step goes
out when the window is where the last one asked (a program may settle on a size of its own); not moved for 500 ms, or anywhere
else, and it is looked at afresh. So the interface thread waits for the other program only in that look, 40 ms at most for its
answer. Three slides that did not last and the window is left for good. A held window is left alone, as `SlideBack` is the lowest
source. Nothing is looked at or moved on while the session is locked, the display is off, a full-screen app is in front or a mouse
button is held (a program may drag its own window without a move loop); what happens then is not caught up later.

## Window commands

`Services/WindowCommands.cs`: half, third, centre, almost maximize, next display, restore, maximize all and minimize others, from
Quick Search and from rows of the shortcut table. The geometry is a pure function of a display's work area (which already leaves out
what the docks reserve); the thirds follow the long side of the display, and the next display gets the same share of its work area.
`WindowCommandRunner` moves with `MoveSource.User`, so no feature undoes a command, and keeps where each window was before the first
one in memory only (until Restore, until the window closes or Dockhaven ends; a move by hand in between starts anew). Elevated,
full-screen and hung windows are left alone with a note; a window without a sizing border is moved but not stretched. The target is
`WindowCommands.Target(windowBehindKeys)`, asked before anything of Dockhaven's comes to the front: never the desktop or the taskbar.
"Maximize all" and "Minimize others" ask whether a window answers (up to 200 ms) last, and only while their 1.5 seconds last.

**Traps of window commands.**
- A program with a smallest size takes the place but not the size: after a failed move the frame it kept is moved back inside the
  work area.
- A window without a sizing border goes to the next display in that display's scaling (its size times the two DPIs): the size from
  before would be forced back on it by the mover's second try, with the content drawn for the other scaling.
- Windows leaves a maximized window on its display whatever place it is given. Restore it first, then put it back.
- Minimizing a window takes the windows it owns along. "Minimize others" passes over every owner of the target, asked one by one
  (`GW_OWNER`): `GA_ROOTOWNER` names an owner for popup windows only, not for an owned form.

## Windows back after a display change

Off at first (Settings, Windows). `Services/DisplaySetup.cs` holds what a setup is (each display's identity, bounds and
scaling; `Display.Key` where `DisplayIdentity` gives none), what is out of place, and `DisplayMemory`: the window places of
each setup and the restore. It is tested with fake windows, displays and clock. `Services/WindowPlacement.Setups.cs` wires
it, only while the switch is on; it then takes the place of the simple move and return in `TopologyChanged`.

- Places are read from `LocationChange` and `Foreground` events, one second later, and count one second after that if the
  setup is still the same: Windows moves windows before it says that the displays changed.
- A change (or sleep and resume) drops what was not counted and waits for three quiet seconds. Then one window is put back
  at a time, so that the next change can stop it. Nothing is read until the last one is done.
- A window in its place is not asked whether it answers; one that needs a move is, one in a callback, also in the rounds that
  try the windows still owed their place.
- Locked, the display off or a full-screen app in front: nothing is read or moved, and no timer waits.
- Only windows out of place are moved, by `WindowMover.PlaceAgain` with `MoveSource.DisplayRestore`: a maximized one is
  restored and maximized again on its display, a minimized one stays minimized and comes back to its place. Elevated,
  full-screen, parked and held windows are not touched; one on another virtual desktop, closed to the tray or not
  answering is tried again later.
- A window the person moves while a change settles stays: a drag or size (`MoveSizeEnd`), and every move made for them
  (`WindowMover.ByPerson`: moves with `MoveSource.User`, the window commands' direct put-backs, workspaces, the app rule menu). Win+arrow and
  the maximize button send no event that tells them apart from Windows' own moves.
- The last 16 setups used are kept; windows that are closed are dropped from all of them at each restore.
- Nothing is written to the journal, so exit and crash recovery do not undo it: the person sees these places as the right
  ones. An entry another feature has in the journal then reads the window as moved since, and leaves it.
- Places are in memory only: window handles do not survive a restart.
- Snapped windows come back to their spot, not to the snapped state. Windows that are maximized again may change their
  order in front of each other.

## Dockhaven's own windows stay up (MinimizeGuard)

`Services/MinimizeGuard.cs`: a surface that must not stay minimized calls `MinimizeGuard.Watch(this, putBack)` in its constructor. It
listens to that window's own messages only. Hidden stays hidden. Settings and dialogs are not watched. Never test it with Win+M or
"minimize all": `Checks.MinimizeAll.cs` minimizes Dockhaven's watched windows one by one.

## Per-app window rules (opacity, always on top, starting place)

`AppWindowRule` (Preferences.cs, saved in `settings.json`) holds `Opacity` (percent, 0 = unchanged, never below 30), `OnTop` and
`Position` (parts of a work area; `Display` says which). `Services/AppRules.cs` cleans what a file holds. The list is in Settings,
Windows (`SettingsWindow.WindowRules.cs`).

- `Services/WindowOpacity.cs` gives windows their look, from the window list (`WindowPlacement.TrackWindows`) and on a rule change
  (`NotifyRulesChanged`). No hook and no repeating timer (only the single look below, and one like it for a start place);
  without a look in any rule and nothing changed, no window is asked.
- It writes `window-looks.txt` (handle, program start, 1 see-through, 2 on top) before the first change. Only a window that was
  neither is changed, so putting back is: not layered, not topmost. It runs when the rule is cleared, on exit (not at session end),
  at the next start and in Dockhaven Recovery.
- **A style change waits for the other program** (`SetWindowLongPtr` sends it `WM_STYLECHANGING`), which can answer a ping and
  then stall there. `NativeLooks` makes the change on a thread of its own and **never waits for it**, also not on exit (at most
  8 changes are under way; the next ones wait their turn). `WindowOpacity` starts one change at a time for a window and takes its
  end on the interface thread; until then the journal keeps the line, and the minimize and open effects leave that window alone.
  On exit a foreground thread keeps the process for 1.5 s at most (`SeeOut`); lines of changes that are not over after 500 ms
  stay for the next start or Recovery.
- A look is given once per window and rule value, so what the person changes afterwards stays.
- **On top is only posted** (`SWP_ASYNCWINDOWPOS`), and a program can keep its place. One look 500 ms after the last request
  decides: not on top yet is noted as a refusal; still on top keeps the journal line for a later exit, start or Recovery. Never
  trust a read right after posting: while a program answers the change, the topmost bit can be off although it then stays on.
  A request not seen to be taken stays "on its way", and a removal is always posted before a line is dropped, also when the
  window reads off: a late request would otherwise stay. A removal posted while the window still read off after a request for
  on top is never confirmed by reading off (that is also how it reads before both arrive): its line stays until a later exit or
  start.
  Recovery waits 100 ms, asks the program whether it answers, and reads then.
- Refused, with a note in the list: windows that are layered already, classes with `CS_OWNDC` or `CS_CLASSDC`, programs running as
  administrator, and programs that take the style away again. **WPF windows do that** (their `WM_STYLECHANGING` handler removes
  `WS_EX_LAYERED` set from outside), so WPF apps cannot be made see-through this way. Always on top works on them.
- The minimize and open effects treat a window Dockhaven layered like any other and give it its opacity back
  (`GenieAnimator.OwnAlpha`). A window an effect has hidden when its rule is due gets it at `WindowOpacity.Shown`, with the rules
  as they are then. `GenieRecovery` takes away only the layered style the effect itself added: writing the old style back after
  Recovery had removed ours would leave a layered window without attributes, which cannot be seen.
- The dock glass (`ScreenGlass`) keeps counting such a window as a window, not as an overlay.
- The starting place goes through the mover (`StartPosition`, `FirstTime(window, "app-position")`), so it is put back like any move
  and a window the person has moved since stays. A window without a sizing border is moved, not sized. `Maximize` goes before it.
- A rule places only windows that open while Dockhaven runs. Those open at the start (every visible one, also on another virtual
  desktop) get opacity and on top, and are marked as already placed, so a restart moves nothing. `TrackWindows` does nothing
  until `Start` has the displays.
- A rule's display that is away: the saved place is used on the display the window opened on. A window that cannot be moved yet
  (no answer) keeps its turn for a short look and the next changes of the window list, four tries in all; one that rejects the
  move gets the note `LookRefusal.Place`. A cleared place that cannot go back now (hidden to the tray) is tried again when the
  list has the window.
- An installed web app's rule goes before its browser's (`AppRules.FindKey`).

## Tiling layouts

`Services/Tiling/TilingHost.cs` starts its own subscriptions only when a display is enabled. It keeps layout order per display and
virtual desktop. A burst of window events requests one reflow, and moves yield between windows so a drag can stop the batch. Cloak
and uncloak events wake the host, and documented Windows APIs identify the desktop of an eligible window. Windows that are
minimized, maximized or on another desktop skip the visible layout. An undersized tile waits for space while preserving its order.

Tiling holds a window once it has a tile. Both forms of display restore yield to tiling, including while the shared journal still
owes the window its former place (`WindowMover.TilingOwns`). Not for a floated window, whose entry is only the way back
(`WindowMover.Float`), and not for a maximized one, which tiling does not lay out. A drag that changes geometry, a window command or a workspace floats a tiled window, and its
manual place wins. Win+arrow and Win+Shift+arrow send no move event, so a window in front that had its tile and is now snapped
(`IsWindowArranged`) or on another display, with the same displays as before, counts as moved by the person too. A window that
repeatedly refuses its tile also floats; pausing starts that count again. A window with a higher-priority owner is left alone.

A tile keeps its display while that is connected, and a display change forgets which tiles had reached their place and how often
they refused. A window that leaves a display only because that display is gone goes back to it when it returns, with its old place from before
tiling, unless the person moves it meanwhile. Windows moves windows before it says that the displays changed, so another set of
displays seen by a layout is taken as that change. A window Windows cannot tell the desktop of keeps its slot; one shown on all
desktops floats (`TilingDesktop.OnAllDesktops`). A tiled window the person maximizes stays maximized and gets its old restore
rectangle when it is put back, in the dock and in Recovery.

Pause or disable returns journaled windows. The shared mover keeps any place that could not be restored and can retry on the
dock's existing window observations after disable. The feature owns no subscriptions while disabled. On exit, startup after a crash,
or in Dockhaven Recovery, the same journal supplies the remaining original places. Recovery leaves a tiled window alone while a
drag is in progress or when the window is elevated or borderless full screen.

**Wiring.** `App.Tiling.cs` makes the host only once a display is switched on, after the startup recovery, and shuts it down before
the shared exit restore. `Models/Features/TilingSettings.cs` holds, per display key, the switch, the layout and the gap; the switch is
per display and every virtual desktop keeps its own order. `Services/Tiling/TilingCommands.cs` are the rows of the shortcut table
(keys only while a display is on; only pause has keys of its own, Ctrl+Alt+Shift+P). A resize arrow moves an edge of the front
window: the one on that side outwards, or else the opposite one inwards. A window rule with "Do not tile" (`AppWindowRule.Float`)
keeps an app out; its app is told by `NativeWindowTracker.Describe` when the window list does not have the window yet. A restored
backup switches no display on. `SettingsWindow.Tiling.cs` warns while PowerToys FancyZones runs, looked for when the window comes
to the front.
