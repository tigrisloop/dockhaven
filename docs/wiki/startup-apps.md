# Startup apps (item 40)

**What it does.** A window that lists what starts at sign-in and turns entries off and on the way Task Manager does. Opened from the Tools menu (`DockUtilities.AddTo`). No setting, and nothing runs while the window is closed.

**Files.** `Services/StartupItems.cs` (the rules and the Windows readers), `StartupAppsWindow.cs`, `Tests/StartupItemsTests.cs`.

**Sources.** `Run` of the person, of the PC and of the PC's 32-bit view; both Startup folders; scheduled tasks with a logon trigger, outside `\Microsoft\Windows\`. Store apps are not listed: the window links to `ms-settings:startupapps`.

**StartupApproved** (undocumented; read from a Windows 11 PC on 2026-12-31). One `REG_BINARY` of 12 bytes per entry, under `Explorer\StartupApproved\Run`, `Run32` or `StartupFolder` of the same hive as the entry. Bytes 1-3 are zero. First byte 02 or 06: on; 03 or 07: off, with the FILETIME in bytes 4-11. No value: on. Anything else (01 was seen once) is shown and never rewritten.

**Invariants.**
- The entry, shortcut and task are never deleted; no listed program is started. Commands are text.
- The bytes from before Dockhaven's first change are in `startup-undo.json` in the data folder, saved before the write. Switching back writes exactly those, or removes the value when there was none. A value changed elsewhere replaces the record. The record is not in the settings backup: it names programs.
- PC entries go through [the elevated tool](elevated-tool.md). A task is switched with its own `Enabled`, and with `schtasks` only when Windows denies that.
- Dockhaven's own entry is the same value `Preferences.StartsAtLogin` reads. An open Settings window reads it again when it comes to the front, unless its switch has an unsaved change.
- A record that cannot be read stops the change. The value is compared again after Dockhaven's question, before the tool runs (Windows' own prompt comes later).
- A task counts only when its logon trigger is switched on.

**Limits.** Startup impact has no documented source: always "Not measured". Publisher is the company in the file's version information, not a checked signature. Tasks this account may not read are not listed.

**By hand.** Compare each kind with Task Manager on Windows 10 and 11; a real switch of a PC entry and of an administrator's task.
