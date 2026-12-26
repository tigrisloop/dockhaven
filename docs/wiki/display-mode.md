# Display mode (the Project button)

Control Center's Project button opens a menu with the four choices of Win+P and a tick at the current one.

Files: `Services/DisplayMode.cs` (Windows calls, guard, trial), `ControlCenter.Display.cs` (menu and question),
`GlassDialog.ConfirmWithin` (the counting question), `App.Main` (the guard's entry), `Tests/DisplayModeTests.cs`.

## How a change runs

1. `SDC_VALIDATE` with the topology flag. Refused: nothing happens, a message says so.
2. The dock starts `Dockhaven.exe --display-guard <dock process id> <trial id>`. The guard reads what is on, then says "ready".
   No guard, nothing to go back to, or the guard of an earlier change still waiting: nothing is changed, a message says so.
3. `SDC_APPLY` with the topology flag, then "applied".
4. The dock asks "Keep this display setup?". The guard allows 15 seconds. Only "keep" leaves the change: "go back", silence
   or a dock that is gone put back the exact layout, failing that the previous mode, failing that the PC's own screen.
5. While `SetDisplayConfig` answers 5 (`ERROR_ACCESS_DENIED`: locked, asleep, a prompt of Windows on its own desktop, a remote
   session) the guard tries the same step again every second until it gets another answer, also after the dock is gone, and
   says "trying". The dock then leaves the way back to it. "Keep", pressed in a question that is still open, still counts.
   Error 31 (`ERROR_GEN_FAILURE`, for example right after waking) is tried five times, then the next step.

## Invariants

- The guard is the only clock. The dialog's countdown is what the person reads; it closes when the guard is done.
- The guard is its own process so that a hung, closed or crashed dock still goes back. It creates no `App`, no window, no mutex.
- One guard at a time (the named event `Local\Dockhaven.Display.guard`), across restarts of the dock: two ways back would
  take turns. The dock never goes back beside a guard that says "trying".
- A session end signals "go back" at once (`DisplayMode.GoBackNow`). The guard asks Windows to be ended after the dock
  (`SetProcessShutdownParameters`, level 0x100). If it is gone all the same without saying it went back or kept, the dock
  goes back itself, once.
- The countdown is the help text of the focused "Go back" button and is announced once more at 5 seconds.
- Tests never reach `SetDisplayConfig`: they pass their own `SetConfig`. Never run a test or check that applies a change.
- The dock re-lays out through the listeners it already had (`DisplaySettingsChanged`, `WM_DISPLAYCHANGE`).

## Traps

- "Connected" counts targets with `targetAvailable` among `QDC_ALL_PATHS`, not active paths: with "PC screen only" one is active.
- `QueryDisplayConfig` names the current mode only with `QDC_DATABASE_CURRENT` and an output for the topology id.
- A power cut within the 15 seconds is not covered: nothing is written to disk.
