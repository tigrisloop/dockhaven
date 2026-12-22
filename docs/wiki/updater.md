# Updater

## Velopack from 1.2.0

Velopack applies updates to `current` after a clean Dockhaven shutdown. The GitHub feed, packages and migration installer are verified against GitHub's size and SHA-256 metadata. The legacy updater described below applies to the Inno versions that use the bridge. See [the implementation and verification notes](../velopack-notes.md).

**What it does.** Checks the GitHub latest release 20 s after start and every 6 h (`App.Updates.cs`), reads the install scope from the uninstall key (`Services/ReleaseUpdate.cs`), and hands download and setup to a helper process that runs as the standard user (`Services/DeElevatedLauncher.cs`).

**Rules.** With automatic update switched on (it is on by default, as the owner asked on 2026-12-20; the installer is unsigned, see the next paragraph), both per-user and all-users installs update in the background; an all-users install makes Windows show its administrator prompt when setup starts (setup is `PrivilegesRequired=lowest` with `/ALLUSERS`), and that prompt is the consent. Portable copies are never updated. Size and SHA-256 are checked; a failed version is remembered so automatic updates do not loop, and so is a version whose setup ended before it was ready (a declined prompt: `RememberRefusedVersion`); a newer release and the manual "Check for updates" still work.

**What the check proves.** The SHA-256 comes from the same GitHub release as the installer (api.github.com `digest`). It proves the download is the file GitHub lists, not who made it. There is no Authenticode check: the installer is unsigned (`docs/CODE_SIGNING.md`), so a check that passes unsigned files would add nothing against a hijacked release. Anyone who can publish to the release can publish a matching hash. Not implemented on purpose; add signature pinning together with SignPath, then make the signed state mandatory.

**Traps.** An elevated Dockhaven uses the linked standard token. UAC off or the built-in Administrator has none (error 1312, `HandoffProblem.NoStandardToken`): then `HandoffMode.SameElevatedToken` runs the helper with the same token after `IsSameLogon`. The helper refuses to run elevated if a standard token exists (`HelperMayRunElevated`). A different administrator than the shell user fails the same-logon check (`DifferentUser`). Both are `InvalidOperationException`s on purpose, so the existing catch still sees them. Failure text comes from `DeElevatedLauncher.FailureTextKey`.

**Open.** The end-to-end update has not been run on Windows 10, elevated, all-users or UAC-off PCs. See `docs/update-test-matrix-1.1.8.md`.
