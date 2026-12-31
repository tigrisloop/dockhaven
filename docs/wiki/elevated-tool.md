# Elevated system tools

The one place where Dockhaven runs something as administrator. Features call it; nothing else should use `runas` for a Windows tool.

## Files
- `Services/ElevatedTool.cs`: the list, the argument shapes, the run.
- `GlassDialog.ConfirmCommand`: the question that shows the command.
- `Tests/ElevatedToolTests.cs`, `Tests/ElevatedToolDialogTests.cs`.

## Use
`await ElevatedTool.RunAsync("pnputil.exe", ["/restart-device", id], owner)` on the UI thread. It returns `Done` (exit code 0), `Declined` (no to Dockhaven's question or to Windows' prompt: nothing changed) or `Failed` (refused, not started, another exit code, or no end within a minute). Do not ask your own question before it for the same step: it already asks.

## Allowed
| Tool | Arguments |
|---|---|
| `reg.exe` | `delete <key> /f` with or without `/reg:32` or `/reg:64`. The key is below `HKLM\SOFTWARE` and is a program's own: not `Microsoft`, `Classes`, `Policies`, `Clients`, `RegisteredApplications`, `ODBC`, `WOW6432Node` or `WowAA32Node` as a whole or anything in them, except one entry of the installed-programs list (`...\CurrentVersion\Uninstall\<name>`). |
| `reg.exe` | `add <StartupApproved\Run, Run32 or StartupFolder of HKLM> /v <name> /t REG_BINARY /d <24 hex digits> /f` |
| `reg.exe` | `delete <StartupApproved\Run, Run32 or StartupFolder of HKLM> /v <name> /f`: one value, to take back what `add` wrote |
| `schtasks.exe` | `/Change /TN \<task> /ENABLE` or `/DISABLE`. Not below `\Microsoft\Windows\`. |
| `pnputil.exe` | `/restart-device <enumerator\device\instance>` |

## Invariants
- A new need means a new shape here, with tests that refuse its near misses. Never add a tool that runs other programs (cmd, PowerShell, msiexec, `schtasks /Create` or `/Run`, `reg import`).
- Arguments go through `ArgumentList`; no quote, control or invisible character is accepted, so the shown command is the command that runs.
- System32 comes from `Environment.SystemDirectory`. Dockhaven.exe is never started as administrator: a user can change its folder.
- The log names the tool and the result, never the arguments.

## Traps
- Only exit code 0 is `Done`. `pnputil` returns 3010 when the PC must restart first: that is `Failed`.
- A tool running as administrator cannot be ended by Dockhaven. After a minute the call gives up; the process stays.
- Keys of the person (`HKCU`) are refused: write them without elevation. Export a key before you remove it; the export only reads, so it needs no elevation.
