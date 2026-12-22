# Publishing Dockhaven to winget

Goal: `winget install tigrisloop.Dockhaven` (issue #10). The manifests for 1.1.4 are in `winget/manifests/t/tigrisloop/Dockhaven/1.1.4/`:

| File | Holds |
|---|---|
| `tigrisloop.Dockhaven.yaml` | package id and version |
| `tigrisloop.Dockhaven.installer.yaml` | Inno Setup installer, per user, x64, Windows 10 2004 or later (`MinimumOSVersion 10.0.19041.0`), silent switches `/VERYSILENT /SUPPRESSMSGBOXES`, the SHA-256 of the release file, the product code from `installer/Dockhaven.iss` |
| `tigrisloop.Dockhaven.locale.en-US.yaml` | name, publisher (Abbas Abdulkareem), MIT licence, description, tags, links |

The SHA-256 (`7464F1D2F7070864FB1756CBC88D9762B2D70B1E514D03D38C1BC46981AC32B6`) is the digest GitHub's release API reports for `Dockhaven-Setup-1.1.4.exe` on the v1.1.4 release. The downloaded installer matched this SHA-256 and the manifests passed `winget validate`.

The 1.1.4 manifests describe an Inno installer. The 1.2.0 draft describes the Velopack installer and uses a different product code.

## Check it on your PC

```powershell
winget validate --manifest winget\manifests\t\tigrisloop\Dockhaven\1.1.4
```

This says `Manifest validation succeeded`. To try a real install from the manifest (this installs Dockhaven for your user, so close a running Dockhaven first):

```powershell
winget settings --enable LocalManifestFiles      # once, as administrator
winget install --manifest winget\manifests\t\tigrisloop\Dockhaven\1.1.4
```

Follow [the initial submission](https://github.com/microsoft/winget-pkgs/pull/504665) for listing status.

## Things that may slow the review

- The installer is not code signed yet (see `docs/CODE_SIGNING.md`). The bot may flag it or SmartScreen may warn on a test install; unsigned packages are accepted but reviewers sometimes ask.
- The package needs Windows 10 2004 (build 19041) or later. `MinimumOSVersion` says so, so older Windows users are told instead of getting a broken install.
- Velopack's `--silent` switch skips launching Dockhaven. Users see setup choices when they open Dockhaven on a fresh profile.

## Velopack draft

The draft is in `winget/manifests/t/tigrisloop/Dockhaven/1.2.0/`. The installer is `tigrisloop.Dockhaven-win-Setup.exe`, using `InstallerType: exe`, `Scope: user`, silent switch `--silent` and Windows 10 19041 or later. Velopack creates the per-user uninstall key named `tigrisloop.Dockhaven`. The versioned Inno bridge is for older updaters during the transition.

After the Velopack asset is published, put its GitHub SHA-256 digest (64 hex digits without `sha256:`) in `InstallerSha256`. Compare the downloaded file's `Get-FileHash` output against that digest before validating.

```powershell
winget validate --manifest winget\manifests\t\tigrisloop\Dockhaven\1.2.0
```

Test installation and upgrade in a disposable Windows profile. Submit only when the published asset, hash, and WinGet upgrade path have been confirmed.
