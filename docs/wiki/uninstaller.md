# Uninstall programs (item 39)

**What it does.** A window that lists the installed programs, runs a program's own uninstaller and afterwards shows folders and registry keys it may have left, each with a confidence level. Opened from the Tools menu (`DockUtilities.AddTo`) and "Uninstall…" in the app grid. No setting, and nothing runs while the window is closed.

**Files.** `Services/InstalledPrograms.cs` (the three Uninstall lists, the uninstall command, the process tree), `Services/LeftoverScan.cs` (the scan and the never-list, `LeftoverRules`), `Services/LeftoverRemoval.cs` (backup, bin, removal), `UninstallerWindow.cs`, `Tests/LeftoverScanTests.cs`, `Tests/LeftoverRemovalTests.cs`, `Tests/UninstallerWindowTests.cs`.

**Invariants.**
- A registry command is never handed to a shell. MSI: only `System32\msiexec.exe /x {code}`, and the code must be the entry's own. Anything else: a full local `.exe` that ShortcutPolicy allows, not under System32 and not a program that runs other programs. Otherwise Windows' apps page opens.
- Leftovers are looked for only when the program's Uninstall entry is gone, and only when the person asks.
- Everything goes through `LeftoverRules`, in the scan and again right before each removal. A link on the way, a path written other than Windows reads it, Windows' and shared names, Dockhaven's own folders, and anything another installed program points to or is named after (the folder itself or a folder directly in it) are refused. A key too large to read in full counts as naming another program. A folder that holds a link is left out.
- Order of a removal: every `.reg` backup, then the bin check for every folder, then folders, then keys. A key with any part the person cannot open is not saved, and counts as a failed backup. A failed backup or a drive without a working Recycle Bin removes nothing; a folder that does not move stops the rest. What the bin cannot hold (a drive's ticked folders together larger than the bin, a path of 260 or more) needs its own yes.
- 32-bit keys are named by their real path below `SOFTWARE\WOW6432Node` and handled with `/reg:64`, so a backup goes back where it came from.
- `HKLM` keys are removed through [the elevated tool](elevated-tool.md), `HKCU` keys without elevation.

**Limits and traps.**
- Which program is "just removed" is known only while the window is open.
- Waiting follows child processes by parent id. An uninstaller that hands its work to a service or another process is not seen; the check of the Uninstall entry is what holds then. A browser an uninstaller opens counts as a child: "Stop" ends the waiting.
- Names are matched whole, without version and "(x64)". A portable program that is not installed can share a name, so a name match is low confidence.
- Another user's per-user programs cannot be seen.
- Backups are in `uninstall-backups` in the data folder; double-clicking a `.reg` file brings the key back.

**By hand.** Real uninstallers that start a second process and end at once; recycling a folder in Program Files (Windows asks for administrator rights); a real `.reg` export and import.
