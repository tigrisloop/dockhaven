# Publishing Dockhaven to winget

Goal: `winget install tigrisloop.Dockhaven` (issue #10). The current manifests (1.2.1) are in `winget/manifests/t/tigrisloop/Dockhaven/1.2.1/`; the 1.2.0 folder beside them is the released version:

| File | Holds |
|---|---|
| `tigrisloop.Dockhaven.yaml` | package id and version |
| `tigrisloop.Dockhaven.installer.yaml` | Velopack installer (`InstallerType: exe`), per user, x64, Windows 10 build 19041 or later, silent switch `--silent`, the SHA-256 of the release file and the product code `tigrisloop.Dockhaven` |
| `tigrisloop.Dockhaven.locale.en-US.yaml` | name, publisher (Abbas Abdulkareem), MIT licence, description, tags, links |

The installer is `tigrisloop.Dockhaven-win-Setup.exe` from the v1.2.x release, not `Dockhaven-Setup-<version>.exe`, which is the Inno bridge for older updaters during the transition. For 1.2.0 the SHA-256 (`CD3CDC6C69B41F73A527CCBDA6A9AC3A64129DE7A9FBC68C2340776E1F94E9EE`) is the digest GitHub's release API reports; on 2026-12-23 the downloaded file matched it and the 1.2.0 manifests passed `winget validate`.

The 1.2.1 installer hash is not known until the 1.2.1 release is published. Its `InstallerSha256` holds the placeholder `REPLACE_WITH_PUBLISHED_GITHUB_SHA256`, so the manifest does not validate yet (see "A new version").

The older folders (up to 1.1.4) describe the Inno installer and use a different product code.

## Check it on your PC

```powershell
winget validate --manifest winget\manifests\t\tigrisloop\Dockhaven\1.2.1
```

This says `Manifest validation succeeded` once the placeholder is replaced. To try a real install from the manifest, use a disposable Windows profile (it installs Dockhaven for that user):

```powershell
winget settings --enable LocalManifestFiles      # once, as administrator
winget install --manifest winget\manifests\t\tigrisloop\Dockhaven\1.2.1
```

Test the upgrade from 1.1.x there too. Submit only when the published asset, hash and winget upgrade path have been confirmed.

## Submission status

[The initial submission](https://github.com/microsoft/winget-pkgs/pull/504665), for 1.1.4, was still open on 2026-12-23. Follow it for listing status.

## A new version

The checksum exists only after the release is published. Until then the new manifest holds the placeholder `REPLACE_WITH_PUBLISHED_GITHUB_SHA256`, and `winget validate` rejects it (`Required field missing. [InstallerSha256]`). To check the rest of a new manifest before publishing, copy it to a temporary folder and put any 64-hex-digit value in place of the placeholder there; never commit that value. After publishing, put the GitHub SHA-256 digest of the setup (64 hex digits without `sha256:`) in `InstallerSha256`, then compare the downloaded file's `Get-FileHash` output against that digest before validating. Copy the same version folder for each release: change `PackageVersion`, the `InstallerUrl` and `ReleaseNotesUrl` tags, and the checksum.

## Things that may slow the review

- The installer is not code signed yet (see `docs/CODE_SIGNING.md`). The bot may flag it or SmartScreen may warn on a test install; unsigned packages are accepted but reviewers sometimes ask.
- The package needs Windows 10 2004 (build 19041) or later. `MinimumOSVersion` says so, so older Windows users are told instead of getting a broken install.
- Velopack's `--silent` switch skips launching Dockhaven. Users see setup choices when they open Dockhaven on a fresh profile.

## Open before the first submission: updating from 1.1.x

Versions 1.1.x were installed with Inno Setup, 1.2.0 and later with Velopack, in another folder and under another uninstall entry. When winget updates such a PC, `UpgradeBehavior: install` puts the new copy beside the old one and leaves the old one, with its sign-in entry, in place. Dockhaven's own updater removes the old copy; winget does not go through it.

Try the update from 1.1.8 or 1.1.9 in a disposable Windows profile before submitting. If both copies stay, `UpgradeBehavior: uninstallPrevious` in the 1.2.0 manifest is the likely answer (the Inno uninstaller keeps the settings); check then whether start at sign-in has to be chosen again. Do not carry that value over to 1.2.1 without a test: it would also uninstall a Velopack copy first.
