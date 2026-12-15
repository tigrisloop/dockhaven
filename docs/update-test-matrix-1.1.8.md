# Update test matrix, Dockhaven 1.1.8 (Fix A)

Rows are the cases that decide whether "Check for updates" and automatic updates work. "Expected" is what the code is meant to do. "Status" says how it was checked. Nothing here was run on a second PC: this PC is Windows 11 build 26200, one admin account, UAC on.

| # | Case | Expected | Status |
|---|---|---|---|
| 1 | Installed per-user, run normally (any Windows) | Checks every 6 h, downloads, restarts. Verified size and SHA-256 | Self-check passes (`--check-updater`); real update between QA builds not run |
| 2 | Installed per-user, "Run as administrator", UAC on | Helper starts in the standard session through the linked token; update and restart as the original user; notice says it restarted without admin rights | Logic and unit tests exist (1.1.6); never run for real |
| 3 | Installed all-users, run normally | Never installs in the background. Manual: asks once, then the Windows administrator prompt (Inno setup raises it). Refusing leaves the old version running | Unit tests for scope and `CanPrepare`; prompt never run |
| 4 | Installed all-users, run as administrator | Same as 2 plus the setup runs with the standard helper, which gets the prompt | Never run |
| 5 | UAC set to "never notify", or built-in Administrator (no standard token) | **New:** the update still runs. Windows has no lower token to drop to, so the helper runs with the same token (no rights gained, no UAC bypass); Dockhaven restarts elevated and shows no "restarted without administrator rights" notice | Decision rules unit-tested; **not run on a UAC-off PC** |
| 6 | Dockhaven started as another administrator (over-the-shoulder) | Refuses. **New:** message says it runs as a different administrator and to reopen as yourself | Decision rule and message unit-tested; not run |
| 7 | Standard user account, all-users install, admin credentials typed in the prompt | Update installs after credentials; cancel leaves old version | Not run |
| 8 | Refused or failed all-users prompt | Old version keeps running, **New:** message about administrator approval. A failure after shutdown records the failed version so automatic updates do not loop | Message unit-tested; recovery path covered by 1.1.6 tests |
| 9 | Portable copy | Not updated: shows "update with the matching local release files" | Existing behaviour |
| 10 | Build without an update feed | Says there is no feed | Existing behaviour |

Windows 10 22H2 and Windows 11 23H2/24H2/25H2 columns: only Windows 11 25H2 (build 26200) exists here. All other cells are "not tested".

## Root causes found by reading the code

- With UAC off or the built-in Administrator, the process token has no linked standard token (Windows error 1312). The hand-off failed and the user saw "Reopen Dockhaven without administrator privileges", which cannot be done on that PC, so the update never ran. Now `PlanHandoff` picks `SameElevatedToken`: the helper uses the same token, after checking the shell has the same user, session and logon (`IsSameLogon`). The helper itself refuses to run elevated whenever a standard token exists (`HelperMayRunElevated`), so UAC-on behaviour is unchanged.
- A different administrator than the signed-in user failed `RequireSameStandardLogon` with the same wrong advice. Now `DifferentUser`.
- A failed or declined prompt for an all-users install showed "could not check or prepare the update". Now it explains the administrator approval.
- The administrator-approval message only shows after the user approved the update, so a failed check is not blamed on it. Not changed on purpose: digest and size checks, the file-transfer guard, the pipe and token checks. No UAC bypass.

## Manual test sheet (needs a person)

1. Build two QA installers with different `/DDockhavenAppId` and an update feed fixture (see docs/test-report-1.1.6.md, "update test kit").
2. Cases 2, 3, 4, 7: install the old QA build, start the new feed, click Check for updates. Expect: prompt, then Dockhaven restarts as you. For 3, 4 and 7 press No on the Windows prompt once and check the old version still runs and the new message shows.
3. Case 5: on a spare PC or VM set UAC to "Never notify", restart, install the old QA build, click Check for updates. Expect: no prompt, the update installs, Dockhaven restarts (elevated). Also run it once from the built-in Administrator account.
4. Case 6: Shift+right-click Dockhaven.exe, "Run as different user" with another admin, click Check for updates. Expect the "different administrator" message.
5. Repeat 1 to 4 on Windows 10 22H2 (issue #8 and #24 ask for Windows 10 testers).
