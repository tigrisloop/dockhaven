# Code signing for Dockhaven (issue #11)

Dockhaven's installer is not signed, so Windows SmartScreen warns "Windows protected your PC" on first run. This compares the three realistic ways to fix that for one maintainer based in Iraq. Facts carry a link; anything I could not confirm is marked **[unverified]**. Checked 2026-12-11.

## Recommendation

**Apply to SignPath Foundation (free).** It is the only option that costs nothing, has no country rule for individuals in its published terms, and has an official GitHub Action. Dockhaven (MIT, public source, built on GitHub-hosted runners, already released) matches its basic conditions, but three points are open: see [Not proven for SignPath](#not-proven-for-signpath). Plan B is an OV certificate from a traditional CA, delivered through a cloud signing service. Azure Artifact Signing is not available to an individual in Iraq.

Do not buy an EV certificate for SmartScreen: since 2024 it no longer removes the warning ([Microsoft](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options)).

## Comparison

| | SignPath Foundation | Azure Artifact Signing (was Trusted Signing) | OV certificate from a CA |
|---|---|---|---|
| **Cost** | Free for open source ([terms](https://signpath.org/terms), [Microsoft's overview](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options)) | About $9.99 a month, needs a paid Azure subscription, billed from the day the account is created ([Microsoft](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options); subscription rule: [quickstart](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart)) | $150 to $300 a year ([Microsoft](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options)) plus any cloud signing fee **[unverified]** |
| **Solo maintainer in Iraq** | Terms name no country limit ([terms](https://signpath.org/terms)). They do require: OSI licence, actively maintained, already released, MFA for every team member, reviewers and an approver for each release. A one-person team doing all three roles is allowed or not **[unverified, ask SignPath]**. Sanctions or export screening of the applicant **[unverified]** | **Not eligible.** Individuals must be in the USA or Canada; organizations only in the USA, Canada, EU, UK, Australia, New Zealand, Japan, South Korea, Singapore, Switzerland, Norway, Israel ([quickstart](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart)). Iraq is on neither list | Microsoft lists the OV option as "Worldwide" ([Microsoft](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options)). Whether a given CA will validate an individual or business in Iraq, and which one **[unverified]** |
| **SmartScreen** | The certificate is "OV-level" ([Microsoft](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options)); Microsoft says reputation builds over time for OV and Artifact Signing alike. Reputation shared across all SignPath-signed projects **[unverified]** | Reputation builds over time, initial warnings expected ([Microsoft](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options)) | Same: reputation builds over time, EV no longer bypasses it since 2024 ([Microsoft](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options)) |
| **GitHub Actions** | Official action `signpath/github-action-submit-signing-request`; for open source all jobs before the request must run on GitHub-hosted runners ([docs](https://about.signpath.io/documentation/trusted-build-systems/github), [action](https://github.com/signpath/github-action-submit-signing-request)) | Official action `azure/artifact-signing-action`, signs in the pipeline with OIDC and the role "Artifact Signing Certificate Profile Signer" ([action](https://github.com/Azure/artifact-signing-action)) | Private keys must sit in a hardware module or cloud HSM since 2023-06-01 ([SSL.com](https://ssl.com/article/code-signing-key-storage-requirements-will-change-on-june-1-2023/)), so CI needs the CA's cloud signing service (for example DigiCert KeyLocker) **[unverified for this project]** |
| **Publisher name users see** | SignPath Foundation, not you ([terms](https://signpath.org/terms)) | Your own validated name | Your own validated name |

## What SignPath asks of the project (from the [terms](https://signpath.org/terms))

- OSI-approved licence without dual licensing (Dockhaven: MIT). Actively maintained and already released (v1.0.6 is).
- Sign only binaries built from your own source. Unsigned upstream libraries may be included (in the package: QRCoder.dll and Velopack.dll).
- No hacking tools. Dockhaven is not one, but it hooks the keyboard and hides the Windows taskbar; whether the reviewer reads that as "circumventing security measures" **[unverified, unlikely]**.
- "Announce system changes": no changes to system configuration without proper warnings. Dockhaven hides and later restores the Windows taskbar and can start with Windows. Check that Settings and the installer say so before you apply **[to check]**.
- Privacy: the README says no telemetry. The updater calls GitHub; the policy sentence SignPath asks for ("will not transfer any information to other networked systems unless specifically requested by the user…") must be true for the update check, or the update check must be described in a privacy policy and be switchable **[to check]**.
- Multi-factor authentication on GitHub and SignPath for everyone on the team.
- Every signed file must name its product and version. Dockhaven's own programs do; Velopack's `Squirrel.exe` names Velopack.
- A "Code signing policy" section on the README with the line "Free code signing provided by SignPath.io, certificate by SignPath Foundation", the team roles and the privacy statement. The section is there; the line waits for their approval. The same words must be linked from the download and release pages.
- The Foundation can pause the subscription or revoke the certificate if the rules are broken. It accepts no liability for software signed with its certificate.

## How the release signs

The workflow has one setting that does the signing: the repository secret `SIGN_COMMAND`, a command with `{{file}}` in it. It is not set yet, so releases are unsigned and the workflow says so in a warning.

- **Velopack package:** `tools/pack-velopack.ps1` hands the command to `vpk pack --signTemplate`, so the files are signed while they are packed. In a local run with vpk 1.2.161 and a stand-in command, vpk called it once for each of `Dockhaven.exe`, `Dockhaven.dll`, `Dockhaven Recovery.exe`, `Dockhaven_ExecutionStub.exe` (the launcher), `Squirrel.exe` (packed as the updater) and then the setup: six calls. `QRCoder.dll` and `Velopack.dll` are other projects' unsigned libraries and are left as they are. Files that already carry a valid signature, such as Microsoft's runtime, are not signed again.
- **Inno bridge:** `tools/sign-files.ps1` signs `Dockhaven.exe` and `Dockhaven Recovery.exe` before Inno Setup packs them, and the bridge setup after it is built: three calls. The uninstaller that Inno Setup creates inside the bridge stays unsigned.
- **`SIGNPATH_REQUIRED`** (repository variable, set to `true`): the run fails if `SIGN_COMMAND` is not set, or if one of the files above has no valid signature afterwards. The name says SignPath; it applies to any certificate.

What the command must do:

- Contain `{{file}}` once, without quotes around it. The quoted path is put there.
- Run from `cmd` on a GitHub-hosted Windows runner. `%NAME%` reads an environment variable.
- Sign that one file in place, wait until it is done, and end with exit code 0 only if it worked.
- Use a tool that is on the runner. The workflow installs no signing tool; a tool from a certificate authority needs one more step in the workflow.

Keep tokens out of the command itself: write `%SIGNPATH_API_TOKEN%` (the workflow passes that secret on) and let the tool read it. vpk and the script do not print the command, also not when it fails. They do show what the signing tool prints, so the tool must not print secrets.

## Not proven for SignPath

A bought certificate fits the pipeline above. SignPath Foundation may not, for these reasons (read 2026-12-26, [terms](https://signpath.org/terms), [GitHub](https://docs.signpath.io/trusted-build-systems/github)):

1. Their GitHub route checks the origin of a build and signs a file that was uploaded as a workflow artifact. It does not sign one file from a command while `vpk pack` runs. Whether they allow a command that uses their API directly is **[unverified]**.
2. Their terms say binaries of other projects must not be signed with their certificate. The updater, the launcher and the base of the setup are prebuilt files of Velopack. Whether these count is **[unverified]**. If they may not be signed, `SIGNPATH_REQUIRED` cannot be used as it is.
3. Every signing request needs a manual approval. One request for each file means nine approvals for each release.

Ask SignPath these before you change anything. If only their GitHub route is allowed, the workflow needs other steps (sign Dockhaven's own files before packing, the setup after).

## What you have to do

Nothing here has been done. Do the steps in this order.

1. **Turn on two-step sign-in** for your GitHub account: GitHub → your picture → Settings → Password and authentication → Two-factor authentication.
2. **Choose one:**
   - **SignPath (free).** Read the "Code signing policy" section of the [README](../README.md#code-signing-policy) and "Privacy and security" above it, and correct anything that is not true. Apply from [signpath.org](https://signpath.org) and ask the three questions under "Not proven for SignPath". Turn on two-step sign-in for the SignPath account too. When they accept the project, add this exact line to the README section, and put a link named "Code signing policy" in the release notes: `Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/)`
   - **Buy a certificate (about $150 to $300 a year).** Ask the certificate authority, before you pay: do you check the identity of a person in my country, and can I sign from GitHub Actions with a cloud service, without a USB token? Send their instructions to whoever maintains the workflow, to add their tool and write the command.
3. **Add the secrets** on GitHub: the repository → Settings → Secrets and variables → Actions → Secrets → New repository secret.
   - `SIGN_COMMAND`: the signing command from the step above.
   - `SIGNPATH_API_TOKEN`: the token, if the command uses it (SignPath, or any other token under this name).
4. **Rehearse.** Do this only while the version in `Dockhaven.csproj` on `main` is higher than the latest release: the same version is refused with "Velopack packaging failed", which has nothing to do with signing. Actions → Release Dockhaven → Run workflow, on `main`. This builds and signs but publishes nothing. Download the `dockhaven-release` files, right-click each setup → Properties → Digital Signatures.
5. **Only when that works, require it:** the same Settings page → Variables → New repository variable, name `SIGNPATH_REQUIRED`, value `true`.

## Sources

- Microsoft, [Code signing options for Windows app developers](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options)
- Microsoft, [Quickstart: Set up Artifact Signing](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart)
- SignPath Foundation, [Terms and conditions](https://signpath.org/terms), [GitHub integration](https://docs.signpath.io/trusted-build-systems/github)
- [signpath/github-action-submit-signing-request](https://github.com/signpath/github-action-submit-signing-request), [Azure/artifact-signing-action](https://github.com/Azure/artifact-signing-action)
- SSL.com, [Code signing key storage requirements change on June 1, 2023](https://ssl.com/article/code-signing-key-storage-requirements-will-change-on-june-1-2023/)
