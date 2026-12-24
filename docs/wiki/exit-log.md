# How the dock ends (exit lines)

**What it does.** Each run of the dock writes one line to `app.log` when it ends: `Dockhaven is closing: <why>. Asked by: <who>. Restart: <yes or no>.` (`Services/ExitLog.cs`, `App.Exit.cs`). `running.marker` in the data folder stands while the dock runs; a start that finds it writes that the previous run ended without a closing line (killed, crashed without a report, power lost).

**Invariants.**
- Only the copy that owns the dock has `App.Exits`. A second copy and helper runs (`--report-issue`, `--mcp`, checks) write no closing line.
- Every path that ends the dock goes through `ExitDock(why, askedBy)`, `ShutDownFor(why, askedBy, restart)`, the session end or the crash handler. A bare `Shutdown()` in the dock copy logs "no reason was recorded".
- A session-end line is written at once, because Windows may stop the process before `OnExit`. The taskbar is restored and the dock closed in the same call, for the same reason.
- A refused close writes a "Dockhaven stays open" line (`ExitLog.StaysOpen`), in `ExitDock`, the update and the migration.
- The dock layout line is written once per layout and at most 40 times per run (`Services/FitNotes.cs`), so it cannot push the exit lines out of the log.

**Session end and Restart Manager.** WPF shuts the app down at the question (`WM_QUERYENDSESSION`), also when the shutdown is then cancelled, and reports a Restart Manager close (`ENDSESSION_CLOSEAPP`) like a shutdown. `SessionEndWatch` subclasses WPF's hidden window on our own UI thread: it answers yes without WPF seeing the question, and only `WM_ENDSESSION` with TRUE runs `App.EndSession`, with the flags from its lParam. The dock registers with `RegisterApplicationRestart` (`--restart`, not after a crash, hang or update reboot), so an installer that calls `RmRestart` starts it again.

**Traps.**
- Do not answer the question with `e.Cancel = true` in `OnSessionEnding`: WPF then answers no and blocks the shutdown or the installer.
- `SessionEndWatch.Attach` takes the `HwndWrapper` windows that exist when it runs: call it at the start of the app.
- An open message box without an owner keeps the process running after `OnExit`, so a run that ended with the session ends its process there.
- Without the lines, a second copy and the dock itself looked the same in the 1.2.0 log.

**Open.** An installer that closes apps through Restart Manager and never calls `RmRestart` leaves the dock closed.
