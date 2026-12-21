# Publishing Dockhaven to winget

Goal: `winget install tigrisloop.Dockhaven` (issue #10). The manifests for 1.1.4 are in `winget/manifests/t/tigrisloop/Dockhaven/1.1.4/`:

| File | Holds |
|---|---|
| `tigrisloop.Dockhaven.yaml` | package id and version |
| `tigrisloop.Dockhaven.installer.yaml` | Inno Setup installer, per user, x64, Windows 10 2004 or later (`MinimumOSVersion 10.0.19041.0`), silent switches `/VERYSILENT /SUPPRESSMSGBOXES`, the SHA-256 of the release file, the product code from `installer/Dockhaven.iss` |
| `tigrisloop.Dockhaven.locale.en-US.yaml` | name, publisher (Abbas Abdulkareem), MIT licence, description, tags, links |

The SHA-256 (`7464F1D2F7070864FB1756CBC88D9762B2D70B1E514D03D38C1BC46981AC32B6`) is the digest GitHub's release API reports for `Dockhaven-Setup-1.1.4.exe` on the v1.1.4 release. The downloaded installer matched this SHA-256 and the manifests passed `winget validate`.

The release has one installer asset, so a manifest has one installer entry (`InstallerType: inno`, `Scope: user`). There is no portable zip to list. The 1.2.0 setup has a new wizard but the same silent switches, `/CURRENTUSER`/`/ALLUSERS` choice and product code, so the existing manifest shape still fits.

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
- A silent first install does not start Dockhaven (the launch step is skipped when silent), so the test machine keeps its taskbar. A silent update restarts Dockhaven only when it was already installed (`installer/Dockhaven.iss`).

## New version

Once the initial submission is accepted, set $version to the new Dockhaven release version. WinGet Create reads the SHA-256 from the installer.

```powershell
wingetcreate update tigrisloop.Dockhaven --version $version --urls "https://github.com/tigrisloop/dockhaven/releases/download/v$version/Dockhaven-Setup-$version.exe" --submit
```

A workflow could run this on each release (`vedantmgoyal9/winget-releaser`), but it needs a personal access token with `public_repo` as a repository secret, so it is not added. Add it when you are ready to keep a token in the repo.
