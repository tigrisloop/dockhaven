# Dockhaven 1.2.0 installer migration

This work started from the local `release/1.2.0` at `65c9a6f`. The app version is still `1.2.0`. The migration is integrated locally on `velopack`.

## What changed

- Velopack and `vpk` are pinned to 1.2.161. The default per-user installation is `%LocalAppData%\tigrisloop.Dockhaven`. The root `Dockhaven.exe` launcher is the sign-in target. The Windows shell uses `Dockhaven` as the application ID.
- Fresh profiles choose startup and taskbar replacement at first launch. Per-user Inno migration verifies the new Setup, preserves the enabled startup choice, and validates the old uninstaller before running it silently. All-users and portable installations need the user’s agreement before installing the new copy. Only the user removes an all-users copy.
- Manual and background updates use the same Velopack path. Both update switches off stops scheduled network requests. The updater checks size and SHA-256 against GitHub for the feed, packages and migration installer. Velopack’s startup auto-apply is disabled.
- The release carries the Velopack setup, update packages and the Inno bridge. WinGet manifests are draft until the published asset’s SHA-256 is available.

## Decisions for Abbas

- Keep `installer/Dockhaven.iss` as the bridge through the end of 1.2.x. Support the default Velopack install path. The upstream `--installto` override can overwrite a user-supplied directory, so Dockhaven never passes it during migration. Migration refuses redirected paths and overlapping settings or installation folders.
- Keep separate self-contained files for Velopack and a single executable for the bridge. Two local builds of the same code with different versions measured these unsigned package sizes.

  | Payload | Setup | Full package | Delta |
  | --- | ---: | ---: | ---: |
  | Folder | 95.97 MiB | 88.75 MiB | 195.86 KiB |
  | Compressed single file | 90.48 MiB | 83.26 MiB | 3.03 MiB |

  Real release deltas depend on the changed files.
- Track the actual Velopack and bridge installers in the performance gate. The unpacked folder measured 189.2 MiB, the Velopack installer 96.0 MiB and the bridge 81.2 MiB. The packaging budgets reflect the new format. The runtime budgets are unchanged.
- A clean WPF shutdown restores the taskbar and releases app resources before Velopack applies an update. Both update modes use `WaitExitThenApplyUpdates` for this. An elevated copy asks the user to reopen it without administrator rights. All-users migration offers a per-user Setup and opens Installed apps for manual removal. The per-machine MSI is deferred.
- Release uploads remain a draft until both installer formats are attached. Older clients poll `releases/latest` and need the bridge as soon as the new release appears. Signing stays unwired pending a SignPath command that runs during `vpk pack`.
- The original Inno bridge can seed first-time taskbar defaults when there is no `settings.json`. Existing settings are kept. Velopack uninstall uses Recovery to restore the taskbar and clear its session journal, while preserving the settings file and user data.
- Older portable binaries cannot display a notice added in this build. An unregistered release executable from this build can offer Setup. Older portable users can also download Setup directly.

## Automated verification

The latest full release gate passed after fixing the desktop harness’s handling of a missed Explorer dialog response. Default-profile performance passed the existing runtime limits. See the [passing rerun and remaining manual checks](test-report-1.2.0.md#passing-release-gate). The earlier runs below record how the two blockers were investigated.

- `velopack-app` passed the Release build, 1,763 xUnit tests, all language checks and the standalone updater check before merge.
- `velopack-migrate` passed the Release build, 1,720 xUnit tests, all language checks and the standalone updater check before merge. The total includes the new migration checks and excludes cases for deleted Inno handoff code.
- `vpk download github` exited successfully with no prior Velopack package in the public Dockhaven feed. Packing produced `tigrisloop.Dockhaven-win-Setup.exe`, a full package and a delta for the test version pair, with no portable ZIP.
- The native local-feed check passed with two packed versions, `TestVelopackLocator` and `SimpleFileSource`. It checked selection, cache verification, download, progress, application, the per-user uninstall record, root-launcher arguments, Start shortcuts and a settings SHA-256 before and after. Run `dotnet tool restore`, then `pwsh -File tools/check-velopack-feed.ps1 -DockhavenExe publish/Dockhaven.exe`.
- The WinGet draft passed `winget validate` with a locally built setup’s hash in a temporary manifest. The checked-in draft still requires the published GitHub hash. The workflow YAML parsed and action references stayed pinned. Release publishing was not exercised against GitHub.
- The full release gate built both installers and passed the updater and focused appbar, clock and layout checks. Its full desktop suite stopped at Live Dock Glass with full-screen decoration pausing active. Its separate new-UI check stopped at Standby. Both checks passed in focused candidate reruns. The installed Inno build also failed the focused Standby check. The current live settings file retained its SHA-256 after the installed dock was restored.
- The first full performance sample measured 3.09 s cold start and 186.6 MiB working set for the candidate, above the existing runtime budgets. The installed Inno build measured 1.71 s and 30.0 MiB on the same PC. A shorter same-code layout comparison with 30 s warm-up and 20 s sampling measured 1.45 s and 41.0 MiB for the folder build, and 1.72 s and 34.9 MiB for the single-file build. The short run is diagnostic evidence. The all-features probe fixture was unavailable.
- On the full rerun, the focused UI checks and all packaging checks passed. The full desktop suite timed out after invoking **Skip this file** in Windows Explorer’s native Move conflict dialog. The formal performance probe measured 1.50 s cold start, 202.2 MiB private bytes, 311.5 MiB working set, 0.28% idle CPU, 0.10% GPU and 230 GDI objects. Working set and GDI objects exceeded the original runtime budgets. The packaging sizes passed. The installed dock reopened from its original executable and its settings SHA-256 matched again. See the [release test report](test-report-1.2.0.md).

### Tests removed or updated

- Removed `UpdateFailureMessageTests`, which tested the deleted pipe and token helper. Its cases were `DifferentAdministratorIsNamedAsSuch`, `AllUsersInstallThatCouldNotBePreparedPointsAtTheAdministratorPrompt`, `OtherFailuresKeepTheGenericMessages`, `AnUpdateHandoffExceptionStillCountsAsAnInvalidOperation`, `ErrorNoSuchLogonSessionIsTheNoLinkedTokenCode`, `OtherTokenErrorsAreNotMistakenForUacOff`, `HandoffModeFollowsWhetherAStandardTokenExists`, `TheHelperRunsElevatedOnlyWhenNothingLowerExists` and `SameLogonNeedsTheSameUserSessionAndLogon`.
- From `UpdateElevationTests`, removed `LaunchDecisionRequiresTheSameUser`, `LaunchTokenMustMatchTheStandardLogon`, `FailedOffersCanBeRetriedManuallyAndAllUsersUpdatesAskWindowsForApproval`, `RestartsAfterAnAuthorizedShutdownOnlyIfSetupFailed`, `InstallerArgumentsQuoteSpacesQuotesAndTrailingSlashes`, `InstallerRequiresCommittedShutdownAndTheOriginalShell`, `RestartMarkerMustBeRecentExactAndUnconsumed`, `OrdinaryRestartAfterFailedSetupDoesNotReportAnUpdate`, `ConsumingAMarkerLeavesTheDirectoryReadyForAnotherUpdate`, `FailedVersionSurvivesRestartAndCanBeReplacedByALaterFailure`, `StandardRestartMarkerAllowsCleanupWithoutShowingAnElevationNotice` and `MalformedMarkerIsConsumed`. Retained the scope test with a direct scope assertion.
- Removed `ALateDockExitIsNotRecordedAsAFailedUpdate` and `CleanupRemovesStagedFilesEvenWithoutAMarkerOrLockFile` from `UpdateRobustnessTests`. Removed `ADeclinedUpdatePromptBlocksTheNextAutomaticTryForThatVersionOnly` and `RememberingARefusalNeverThrowsWhenTheFolderIsUnusable` from `FixesSecurityTests`. Their staged helper files and Inno refusal markers are no longer created.
- Kept the asset-selection and tamper checks and pointed them at the Velopack setup for the exact migration release. Kept the file transfer guard and scope, junction, version and settings tests.

## Manual Windows checklist

Run on a Windows 10 build 19041 VM and on Windows 11. Use a standard Windows account first, then repeat the elevation check with an administrator. Take a VM snapshot before switching profiles or installer versions.

1. **Fresh setup.** Run `tigrisloop.Dockhaven-win-Setup.exe` with its default path. Verify no UAC prompt. Check both first-run selections and change them once to confirm they work. Find **Dockhaven** and **Dockhaven Recovery (restore the Windows taskbar)** in Start. Pin Dockhaven, launch it from the pin and confirm Windows groups it under one icon. Enable startup, reboot and confirm the dock starts. Use `reg query HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v Dockhaven` and verify it targets the root `Dockhaven.exe`.
2. **Local update with live UI.** Run the commands below in a clean VM to pack two QA builds. From the same PowerShell session, launch the first installed root stub. Turn off automatic updates, save a visible preference and confirm that startup is on. Use `Get-FileHash "$env:LocalAppData\Dockhaven\settings.json"` just before the manual check. Open **Settings → About Dockhaven → Check for updates**, accept the prompt, observe progress and verify version `9.91.1` after restart. Compare the saved hash and Run command.
3. **1.1.9 per-user.** After both release assets are available on GitHub, restore the clean snapshot and install 1.1.9 for the current user. Set a custom layout, enable startup and replace the Windows taskbar. Record the settings hash and Run command. In About, check for updates and accept the bridge. Confirm the Dockhaven migration notice, one Dockhaven entry in Installed apps, the same settings hash, the root-stub startup target and the replaced taskbar.
4. **1.1.9 all-users.** Restore the clean snapshot and install with `/ALLUSERS` as an administrator. Sign in to the test account and update through the bridge. Decline the notice once and confirm the existing copy is untouched. Use the manual check to accept the per-user install, then confirm Windows opens Installed apps. Remove the old entry yourself. If Inno offers to delete data, choose **No**.
5. **Old Inno portable.** Extract a legacy portable archive and copy that folder for the test. Put the new bridge build’s published `Dockhaven.exe` in the test copy only. Open it without an uninstall registration for that directory. Decline the migration notice, then use the manual check and accept the offer. Confirm that both portable directories and their data still exist.
6. **Release files.** In the release output, check for `tigrisloop.Dockhaven-win-Setup.exe`, `Dockhaven-Setup-1.2.0.exe`, `releases.win.json` and a full `.nupkg`. Check that `Get-ChildItem -Recurse -Filter '*Portable.zip'` returns no file.
7. **Uninstall.** Enable startup and replace the taskbar, then uninstall from Installed apps. Verify the Windows taskbar returns, the Dockhaven Run value and both Start shortcuts are gone, and the settings hash still matches.
8. **Elevation.** Open Dockhaven with **Run as administrator**. Check for updates. Verify it asks you to reopen without administrator rights. Reopen normally, repeat the update and use Task Manager’s **Elevated** column to confirm the restarted dock runs without elevation.
9. **Background opt-out.** Turn off both update switches, close Dockhaven and reopen it. Open Resource Monitor’s **Network** tab, select `Dockhaven.exe` and wait at least 30 seconds. Keep unrelated network widgets closed during this check. Confirm there is no GitHub request until you manually check for updates.
10. **SmartScreen.** Download the unsigned setup from GitHub in the VM and open the downloaded file. Record the warning Windows shows for that download.

### Build the local UI test feed

The local feed switch is compiled only into QA builds. These commands are for a disposable VM. They use the production package ID and will otherwise replace an existing Velopack installation with the same ID.

```powershell
dotnet tool restore
$qa = Join-Path $env:TEMP ('dockhaven-qa-' + [guid]::NewGuid().ToString('N'))
$feed = Join-Path $qa 'feed'
foreach ($version in '9.91.0', '9.91.1') {
    $payload = Join-Path $qa $version
    dotnet publish -c Release -p:PublishProfile=WindowsInstaller -p:PublishSingleFile=false `
        -p:EnableCompressionInSingleFile=false -p:DefineConstants=DOCKHAVEN_VELOPACK_QA `
        -p:UpdateRepository=tigrisloop/dockhaven "-p:Version=$version" -o $payload
    if ($LASTEXITCODE) { throw 'QA publish failed.' }
    pwsh -File tools/pack-velopack.ps1 -Version $version -PublishDirectory $payload -ReleaseDirectory $feed
    if ($LASTEXITCODE) { throw 'QA packaging failed.' }
    if ($version -eq '9.91.0') {
        Copy-Item (Join-Path $feed 'tigrisloop.Dockhaven-win-Setup.exe') (Join-Path $qa 'Setup-9.91.0.exe')
    }
}
$env:DOCKHAVEN_QA_LOCAL_FEED = $feed
Start-Process (Join-Path $qa 'Setup-9.91.0.exe') -ArgumentList '--silent' -Wait
Start-Process (Join-Path $env:LocalAppData 'tigrisloop.Dockhaven\Dockhaven.exe')
```
