# UI hang watchdog

Says when the window thread stopped running work, and what it was doing. Code: `Services/UiWatchdog.cs`,
tests: `Tests/UiWatchdogTests.cs`.

## What it does
- A background thread asks the dispatcher (Input priority) for an empty piece of work every 250 ms. Only one question
  is open at a time. No answer for 1 s writes one line to app.log: `UI hang: ... while: <work>`.
- `DiagnosticReport` adds the last such line to the issue draft as "work, date". A line for `Start` or `Exit` is named
  only when the log and `app.log.old` hold no other.
- Started as the last step of `App.OnStartup` for a real dock only (not for checks, `--report-issue` or `--mcp`). The
  first check waits for the dispatcher to be idle, so the start itself is not watched.

## Invariants
- The work is a value of the `UiWork` enum, never a string: it goes into a public draft. `LastHang` takes only the date
  and a known word out of the log.
- Label real work with `using var busy = UiWatchdog.Doing(UiWork.X);`. Window thread only, never across an `await`.
  Nested work puts the outer label back. A shared helper that a worker thread could call uses `DoingHere`, which
  notes nothing off the window thread.
- `AppLog` writes its date with the invariant culture: `LastHang` copies it into the public draft.
- No check while locked or the display is off (`SessionPause`, the thread sleeps), while a full-screen app is in front
  (full dock only: its tracker sets `UiWatchdog.FullScreen`), or under a managed debugger.
- A gap of more than 1 s between two checks (sleep, a held watchdog thread) is not counted.
- One line per hang, at most 10 lines an hour.

## Traps
- A message box does not count: its own message loop still answers.
- Not every place that starts a program is labelled (run as administrator, show in folder, drop onto an item,
  workspaces and others), so a hang there reads `Unnoted`.
- A new label needs a new `UiWork` name. Renaming one drops older log lines from the issue draft.
- Tests that turn `SessionPause` "off" run alone (collection `UiWatchdog`).
