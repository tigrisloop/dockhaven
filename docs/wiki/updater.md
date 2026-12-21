# Updater

**What it does.** Checks the GitHub latest release 20 s after start and every 6 h (`App.Updates.cs`), reads the install scope from the uninstall key (`Services/ReleaseUpdate.cs`), and hands download and setup to a helper process that runs as the standard user (`Services/DeElevatedLauncher.cs`).

**Rules.** Per-user installs update in the background; all-users installs only after the user agrees, and Windows shows its administrator prompt (setup is `PrivilegesRequired=lowest` with `/ALLUSERS`). A copy that was not installed with Setup (for example one you published yourself) is never updated; About shows "Not installed" for it. Size and SHA-256 are checked; a failed version is remembered so automatic updates do not loop.

**Traps.** An elevated Dockhaven uses the linked standard token. UAC off or the built-in Administrator has none (error 1312, `HandoffProblem.NoStandardToken`): then `HandoffMode.SameElevatedToken` runs the helper with the same token after `IsSameLogon`. The helper refuses to run elevated if a standard token exists (`HelperMayRunElevated`). A different administrator than the shell user fails the same-logon check (`DifferentUser`). Both are `InvalidOperationException`s on purpose, so the existing catch still sees them. Failure text comes from `DeElevatedLauncher.FailureTextKey`.

**Open.** The end-to-end update has not been run on Windows 10, elevated, all-users or UAC-off PCs. See `docs/update-test-matrix-1.1.8.md`.
