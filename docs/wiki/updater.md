# Updater

## Velopack from 1.2.0

Velopack applies updates to `current` after a clean Dockhaven shutdown (`WaitExitThenApplyUpdates` in `App.Updates.cs`, silent when the check runs in the background). The GitHub feed, packages and migration installer are verified against GitHub's size and SHA-256 metadata. Older Inno installs still use the bridge check described below. See [the implementation and verification notes](../velopack-notes.md).

**What it does.** Checks the GitHub latest release 20 s after start and every 6 h (`App.Updates.cs`). The release feed and its size and SHA-256 come from `Services/VerifiedGitHubUpdates.cs`. The bridge check for Inno installs is `ReleaseUpdate.CheckAsync` in `Services/ReleaseUpdate.cs`, with `Services/InnoMigration.cs` for the move to Velopack.

**Rules.** Automatic update is on by default (README, Updates). With it on, updates are checked and applied in the background. An elevated copy does not update: it shows a notice and asks you to reopen Dockhaven without administrator rights (`App.Updates.cs`). The manual "Check for updates" still works.

**What the check proves.** The SHA-256 comes from the same GitHub release as the installer (api.github.com `digest` field, read in `VerifiedGitHubUpdates.cs`). It proves the download is the file GitHub lists, not who made it. There is no Authenticode check: the installer is unsigned (`docs/CODE_SIGNING.md`), so a check that passes unsigned files would add nothing against a hijacked release. Anyone who can publish to the release can publish a matching hash. Not implemented on purpose; add signature pinning together with SignPath, then make the signed state mandatory.

**Traps.** The old de-elevation handoff (`DeElevatedLauncher.cs`, the named pipe and the token helper) was removed with the Velopack move. Do not look for it or its failure texts. The bridge's silent update switches are still in `installer/Dockhaven.iss` (see [installer](installer.md)).

**Open.** The end-to-end update has not been run on Windows 10, elevated, all-users or UAC-off PCs. See `docs/update-test-matrix-1.1.8.md`.
