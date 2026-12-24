# How the dock ends (exit lines)

**What it does.** Each run of the dock writes one line to `app.log` when it ends: `Dockhaven is closing: <why>. Asked by: <who>. Restart: <yes or no>.` (`Services/ExitLog.cs`, `App.Exit.cs`). `running.marker` in the data folder stands while the dock runs; a start that finds it writes that the previous run ended without a closing line (killed, crashed without a report, power lost).

**Invariants.**
- Only the copy that owns the dock has `App.Exits`. A second copy and helper runs (`--report-issue`, `--mcp`, checks) write no closing line.
- Every path that ends the dock goes through `ExitDock(why, askedBy)`, `ShutDownFor(why, askedBy, restart)`, the session end or the crash handler. A bare `Shutdown()` in the dock copy logs "no reason was recorded".
- A session-end line is written at once, because Windows may stop the process before `OnExit`.
- The dock layout line is written once per layout and at most 40 times per run (`Services/FitNotes.cs`), so it cannot push the exit lines out of the log.

**Restart Manager.** An installer can ask the dock to close (`ENDSESSION_CLOSEAPP`). WPF reports it like a shutdown and closes the app. Only the lParam of `WM_QUERYENDSESSION` tells the two apart, and WPF receives it on a hidden window of its own, so `SessionEndWatch` reads it with a hook on our own UI thread. The dock registers with `RegisterApplicationRestart` (`--restart`, not after a crash, hang or update reboot), so an installer that calls `RmRestart` starts it again.

**Traps.**
- WPF closes the app when it is asked (`WM_QUERYENDSESSION`), not when the session really ends. A shutdown or sign-out that is then cancelled leaves the dock closed (open, below).
- Without the lines, a second copy and the dock itself looked the same in the 1.2.0 log.

**Open.** A cancelled shutdown closes the dock and nothing starts it again. An installer that closes apps through Restart Manager and never calls `RmRestart` does the same.
