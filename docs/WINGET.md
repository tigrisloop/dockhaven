# Publishing Dockhaven to winget

Goal: `winget install tigrisloop.Dockhaven` (issue #10). The manifests for 1.1.0 are in `winget/manifests/t/tigrisloop/Dockhaven/1.1.0/`:

| File | Holds |
|---|---|
| `tigrisloop.Dockhaven.yaml` | package id and version |
| `tigrisloop.Dockhaven.installer.yaml` | Inno Setup installer, per user, x64, Windows 11 or later (`MinimumOSVersion 10.0.22000.0`), silent switches `/VERYSILENT /SUPPRESSMSGBOXES`, the SHA-256 of the release file, the product code from `installer/Dockhaven.iss` |
| `tigrisloop.Dockhaven.locale.en-US.yaml` | name, publisher (Abbas Abdulkareem), MIT licence, description, tags, links |

The SHA-256 (`546472B31CC493B32272980D11FA75D9A478FA5DDF74DE8EF7A649B979E37F83`) is the digest GitHub's release API reports for `Dockhaven-Setup-1.1.0.exe` on the v1.1.0 release. It was not re-hashed from a full download (70 MB was too slow here), so run `Get-FileHash` on the downloaded installer once before you submit; `wingetcreate update` also recomputes it for you.

## Check it on your PC

```powershell
winget validate --manifest winget\manifests\t\tigrisloop\Dockhaven\1.1.0
```

This says `Manifest validation succeeded`. To try a real install from the manifest (this installs Dockhaven for your user, so close a running Dockhaven first):

```powershell
winget settings --enable LocalManifestFiles      # once, as administrator
winget install --manifest winget\manifests\t\tigrisloop\Dockhaven\1.1.0
```

## Submit it (you do this; nothing was submitted)

The pull request goes to <https://github.com/microsoft/winget-pkgs> from your own fork. The simplest way is Microsoft's `wingetcreate`:

```powershell
winget install Microsoft.WingetCreate
wingetcreate submit winget\manifests\t\tigrisloop\Dockhaven\1.1.0
```

`wingetcreate` asks you to sign in to GitHub in the browser, forks `winget-pkgs`, adds the folder and opens the pull request. Microsoft's bots then validate it: the installer must install silently, run without a prompt, and pass a Windows Defender scan.

## Things that may slow the review

- The installer is not code signed yet (see `docs/CODE_SIGNING.md`). The bot may flag it or SmartScreen may warn on a test install; unsigned packages are accepted but reviewers sometimes ask.
- The package needs Windows 11. `MinimumOSVersion` says so, so Windows 10 users are told instead of getting a broken install.
- A silent first install does not start Dockhaven (the launch step is skipped when silent), so the test machine keeps its taskbar. A silent update restarts Dockhaven only when it was already installed (`installer/Dockhaven.iss`).

## New version

For each release, update with the new installer URL (the SHA-256 is read from the file):

```powershell
wingetcreate update tigrisloop.Dockhaven --version 1.0.7 --urls https://github.com/tigrisloop/dockhaven/releases/download/v1.0.7/Dockhaven-Setup-1.0.7.exe --submit
```

A workflow could run this on each release (`vedantmgoyal9/winget-releaser`), but it needs a personal access token with `public_repo` as a repository secret, so it is not added. Add it when you are ready to keep a token in the repo.
