# Security and reliability review 1.2.1: windows, desktop, dock

The first part of the release review: ten findings.

Each finding was checked in the code first. Each fix has a test that failed before it, on fakes or on windows the test made. Finding 4
needed no new fix.

| # | Severity | Finding | Fix | Test |
| --- | --- | --- | --- | --- |
| 1 | High | An app that answers a ping and then stalls inside the style change held the dock, when an opacity rule was applied and at exit. | `NativeLooks` changes the style on a thread of its own and waits 200 ms. After that the result is "not known": the journal line stays, and the change is asked again at the next change of the window list, the next start or Recovery. A window has one write at a time, so its writes keep their order, and a program that stalls holds up no other. No thread exists until a rule changes a window. | A real window that stalls in the style change: the call returned after about 10 s before, and returns within the limit now. Fake windows: the line stays on exit and when the rule is cleared. |
| 2 | High | A program could reject the posted way back. Windows had queued the call, so it counted as done: the journal line was deleted and the strip went, with the window still at the edge. Dockhaven Recovery did the same. | A line stays until the window shows the place asked for, or has at least left where it was. The dock reads once, without waiting; after a wallpaper click it looks three more times, 300 ms apart, and then puts the strip back, so that a click on it asks again. At exit nothing waits: the line stays for the next start or Recovery, and is dropped there if the window has left in the meantime. Recovery waits 200 ms and else keeps the line. | A fake that queues and rejects, and a real window that refuses moves (dock and Recovery): the line was gone, and stays now. |
| 3 | Medium | Slow windows were asked one after another in one callback (ten cost two seconds), also windows that needed no move. The "all windows" commands asked before they looked at their time limit. | Display restore reads what it can without asking, asks only a window that needs a move, and asks one in a callback, also in the rounds for windows still owed their place. "Maximize all" and "Minimize others" do the cheap checks and the time limit first. | Ten slow windows: 4000 ms in one callback before, at most 200 ms now; all get their place once they answer. Eighteen or more slow windows for a command: 4000 ms before, under 1.7 s now. |
| 4 | Medium | A display change could undo a move made by hand after a Reveal had returned the window. | Already answered by the change for tiling: the way back gives the window to the feature that had it before, and the display change forgets only what Reveal still owns. The new read-back does not bring it back: a window already asked to return keeps the record of where it was. | A move by hand, then a display change and exit: the window stays (passed before this fix). The same before the later look: fails without that record. |
| 5 | Medium | An always-on-top request that the program took late could outlive the cleanup: the 500 ms look dropped the pending mark, and exit then read "not on top" and dropped the line. | A request not seen to be taken stays pending, and a removal is posted before any on-top line is dropped, also when the window reads "not on top". | A request that arrives after exit, after the rule was cleared, and after a killed run: the window ends not on top. |
| 6 | Medium | A window command for the place a window already had ended before the starting-place rule's journal line was cleared: clearing the rule or exiting undid the choice. | A move by the person forgets the line also when nothing has to move. | Left Half on a window a rule had put there, then the rule cleared and exit: it went back before, and stays now. |
| 7 | Medium | Recovery accepted records that cannot be true: start time 0 matched a failed look-up, and numbers were cut to 32 bits unchecked. | Recovery drops a record without a positive start time, with an unknown flag, with a number farther than a million pixels, or with a window rectangle without a size. It does so before any call that changes a window. | Each kind moved or changed a test window before and leaves it alone now. |
| 8 | Medium | With the compact dock, the note that a picture-in-picture source had closed could appear over a full-screen app. | That note is the only one of picture in picture that nobody asked for. It is dropped while a full-screen app is in front. Answers to something just done still show. | A source closes with a full-screen app in front: nothing is told, also not later. |
| 9 | Low | With the compact dock an icon could hop over a full-screen app, because only the full dock told the compact one. | The compact dock asks the one question itself (`App.FullScreenAppInFront`, the answer of `FullScreen.AppInFront`), and still takes the full dock's word. | The dock's answer with and without a full-screen app, and with the full dock's word. |
| 10 | Low | Every change of the window in front walked the window stack, with smart hide and adaptive glass both off, and on a locked session. | `CheckWindows` returns unless one of the two uses the answer and the dock is awake. | No walk in either case, one walk when the answer is used. |

Checked and right (from the reviewer): display restore releases hooks, subscriptions and timer when off; Slide Back cancels its
timers; picture in picture releases its listeners with the last picture. Startup runs Genie recovery before window-look recovery; exit
ends the animators before undoing opacity. Shelf and display-guard launches pass `ShortcutPolicy.Allowed`. The elevated helper uses
fixed System32 tools and checks its arguments; nothing calls it in this release. Picture-in-picture titles stay in the UI; the public
diagnostic draft takes only an allowed label and date.

Not checked (from the reviewer): live lock, sleep, Explorer restart, mixed DPI, installer, full screen. The reported spontaneous exits
are not explained by this review.

Seen while fixing, not changed:

- Dockhaven Recovery changed the see-through style directly, so a program that stalls there held it. That write now has a thread of its
  own and 200 ms; after that the line stays. A real window that stalls held it for 5 s before.
- A program that takes the new size of a way back but not the place counts as back.
- The minimize effect and its recovery write the style of other windows directly too; this review did not cover them.
- With the compact dock, other notes of the app (such as "update available") can still show over a full-screen app.


## Second check

A second reviewer read the merged fixes. Five points of this part were real and are fixed, each with a test that failed before.

| Severity | File | Risk | Result |
| --- | --- | --- | --- |
| High | `Services/WindowOpacity.cs` | Each stalled window cost the window thread 200 ms and left a thread behind: ten froze one pass for two seconds | The window thread waits for no program, also not on exit. A change is made on another thread, at most eight at a time, and its end is taken when it comes. This replaces the 200 ms wait of finding 1 |
| Medium | `Services/GenieAnimator.cs` | The minimize effect could start while a change of the window's style was still on its way, and one would write over the other | No effect for a window with a change on its way |
| Medium | `Services/WindowOpacity.cs` | With a request for on top and its removal both on their way, one look could read "off" before either had arrived and drop the journal line | The line stays until a later exit or start sees the window off the top |
| Medium | `Recovery/Recovery.cs` | A record with a last mover or movers that do not exist was taken; a tiled window with a wrong last mover got past the tiling guard | Both are checked, and the last mover must be one of the movers |
| Medium | `Overlays.cs`, `QuickSearch.Pictures.cs` | Closing Quick Search left its icon reads queued, and a blocked read kept one thread for each closed window | Closing drops the reads that wait, and all windows share one thread |

Accepted limits: eight programs stalled inside a style change at the same time hold all further opacity changes until one of
them answers. A read of an icon that the disk holds delays the other file icons until it returns; rows keep the icon of their
kind. On exit the journal can keep a line for a window that did go back; the next start takes it off.

Not tested: a real program that stalls (test windows stand for it), exit with such a program on screen, and a disk that sleeps.

## Third check

The last review found three more points in this part. Each was checked in the code, fixed, and has a test that failed before.

| Severity | File | Risk | Result |
| --- | --- | --- | --- |
| Medium | `Services/WindowMover.cs` | A return after a crash that was not seen kept its line, and the next move of a feature sent a window the person had moved since back to the old place | A window that is neither where it was then nor where it was to go counts as moved by hand, and its present place is recorded |
| Low | `Services/WindowOpacity.cs` | A see-through change still on its way at exit could leave the window see-through | It is followed by the way back, inside the same 1.5 s; the line goes only when that is done within 500 ms |
| Low | `Services/SelectionGrab.cs` | A clipboard that stayed busy after "Replace selection" wrote it lost the old content | One more wait at the end; the old content goes back only if what is there is still what was written |

Not tested: a real program that stalls at exit, a real clipboard held by another program, and a crash followed by a real program
that is late with its move.