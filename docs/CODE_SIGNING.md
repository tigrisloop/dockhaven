# Code signing for Dockhaven (issue #11)

Dockhaven's installer is not signed, so Windows SmartScreen warns "Windows protected your PC" on first run. This compares the three realistic ways to fix that for one maintainer based in Iraq. Facts carry a link; anything I could not confirm is marked **[unverified]**. Checked 2026-12-11.

## Recommendation

**Apply to SignPath Foundation (free).** It is the only option that costs nothing, has no country rule for individuals in its published terms, and has an official GitHub Action. Dockhaven (MIT, public source, built on GitHub-hosted runners, already released) matches its published conditions. Plan B is an OV certificate from a traditional CA, delivered through a cloud signing service. Azure Artifact Signing is not available to an individual in Iraq.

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
- Sign only binaries built from your own source. Unsigned upstream libraries (WebView2, QRCoder, System.Management) may be included.
- No hacking tools. Dockhaven is not one, but it hooks the keyboard and hides the Windows taskbar; whether the reviewer reads that as "circumventing security measures" **[unverified, unlikely]**.
- "Announce system changes": no changes to system configuration without proper warnings. Dockhaven hides and later restores the Windows taskbar and can start with Windows. Check that Settings and the installer say so before you apply **[to check]**.
- Privacy: the README says no telemetry. The updater calls GitHub; the policy sentence SignPath asks for ("will not transfer any information to other networked systems unless specifically requested by the user…") must be true for the update check, or the update check must be described in a privacy policy and be switchable **[to check]**.
- Multi-factor authentication on GitHub and SignPath for everyone on the team.
- A "Code signing policy" section on the README with the line "Free code signing provided by SignPath.io, certificate by SignPath Foundation", the team roles and the privacy statement.
- The Foundation can pause the subscription or revoke the certificate if the rules are broken. It accepts no liability for software signed with its certificate.

## Steps to apply (you do these)

1. Read <https://signpath.org/terms> and apply from <https://signpath.org/>. Turn on MFA on GitHub first.
2. Add the "Code signing policy" section to the README (after SignPath accepts, with their wording).
3. In SignPath: create the project `dockhaven`, a signing policy `release-signing` and an artifact configuration that signs `Dockhaven-Setup-*.exe` (a zip containing the installer). Copy the organization ID.
4. In GitHub, Settings, Secrets and variables, Actions: add the secret `SIGNPATH_API_TOKEN` and the variable `SIGNPATH_ORGANIZATION_ID`. Set the Actions variable `SIGNPATH_REQUIRED` to `true` to block releases if the signing configuration goes missing.
5. Connect the [SignPath GitHub App and trusted build system](https://docs.signpath.io/trusted-build-systems/github). If the signing policy restricts source refs, allow this release workflow on `main` as well as the release tags.
6. On GitHub, open **Actions → Release Dockhaven → Run workflow** and select `main`. The run requires SignPath, verifies the installer's Authenticode signature, and uploads the installer to the workflow run. Only a tag push can publish a release.
7. After signing verification passes, push a release tag that matches the version in `Dockhaven.csproj`. Download the published installer and verify its Authenticode signature.

## What `release.yml` does now

The `build` job checks the signing configuration before compiling the installer. It requests the signature and verifies it before uploading the final installer. The signing steps require both `SIGNPATH_API_TOKEN` and `SIGNPATH_ORGANIZATION_ID`. Partial configuration fails the workflow. The token is available to the configuration check and the signing action. All actions are pinned to a commit SHA.

- It signs the installer. The installer is the only release asset (there is no portable exe to sign). The workflow installs the newest Inno Setup (`choco upgrade innosetup`) because the setup script needs 6.6 or newer. The setup's version resource (company, product, description) is filled in, but only a signature gives Windows a verified publisher name.
- The `Dockhaven.exe` inside is not signed, so SmartScreen on the installed program may still warn until it is. Signing it too means a second SignPath request on the publish folder before Inno Setup runs (or Inno's `SignTool`), which is not drafted.
- The signing check was tested locally with optional signing, partial configuration, required signing without credentials, and complete configuration. End-to-end signature verification requires SignPath onboarding.

## If SignPath says no: OV certificate

1. Pick a CA that validates individuals or sole proprietors in your country and offers cloud signing (ask each before paying).
2. Use its GitHub Action or CLI in the same place as the SignPath step, signing `Dockhaven.exe` before Inno Setup and the installer after.
3. Budget $150 to $300 a year; expect SmartScreen warnings to fade only after enough downloads.

## Sources

- Microsoft, [Code signing options for Windows app developers](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options)
- Microsoft, [Quickstart: Set up Artifact Signing](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart)
- SignPath Foundation, [Terms and conditions](https://signpath.org/terms), [GitHub integration](https://about.signpath.io/documentation/trusted-build-systems/github)
- [signpath/github-action-submit-signing-request](https://github.com/signpath/github-action-submit-signing-request), [Azure/artifact-signing-action](https://github.com/Azure/artifact-signing-action)
- SSL.com, [Code signing key storage requirements change on June 1, 2023](https://ssl.com/article/code-signing-key-storage-requirements-will-change-on-june-1-2023/)
