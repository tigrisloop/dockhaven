# Installer

## Velopack from 1.2.0

Current setup takes the default per-user location, with a root launcher and an updatable `current` folder. The uninstaller keeps user settings. The original Inno setup described below continues as the 1.2.x bridge. See [the implementation and verification notes](../velopack-notes.md).

**First-run choices.** The Velopack setup has no option pages, so the app asks a new user once whether Dockhaven starts at sign-in and replaces the taskbar (`Services/FirstRun.cs`, window in `GlassDialog.cs`, called from `App.OnStartup` after the second-copy check). It asks only an installed copy, right after Setup (Velopack's first run or the `dockhaven-first-run` marker), when none of the settings files exists. It does not ask after an Inno migration, or when a startup entry already exists (the entry carries no argument, so a sign-in start cannot be told from a manual one). Invariant: the call stays before anything that saves settings, or nobody is ever asked. Trap: 1.2.0 never made the call on a normal start, so its installs still carry the marker; their saved settings keep them from being asked. `tools/perf-probe.ps1` seeds a `settings.json` so the question can never wait there.

**What it does.** Both setups are self-contained, so there is no .NET runtime step, and there is no portable zip, portable exe or framework-dependent setup. The Velopack and bridge files are built separately (docs/velopack-notes.md). The Velopack setup is `tigrisloop.Dockhaven-win-Setup.exe` (`tools/pack-velopack.ps1`). The Inno bridge is `installer/Dockhaven.iss`, which builds `Dockhaven-Setup-<version>.exe` (Inno Setup 6.6 or newer). The release workflow publishes both.

**Build.** `dotnet publish -c Release -p:PublishProfile=WindowsInstaller -p:UpdateRepository=tigrisloop/dockhaven -o <dir>`, then `ISCC.exe /DAppVersion=<v> "/DSourceDir=<dir>" "/DOutDir=<out>" installer\Dockhaven.iss`. Use absolute paths. `tools/release-gate.ps1 -Full` does both (step "installer") and no longer needs the dock closed.

**Wizard.** `WizardStyle=modern dynamic`: follows the Windows light or dark mode. Art is `installer/art/*.png`, drawn by `tools/make_installer_art.py` (light and dark panel at four display scales, transparent header logo). Only the product name is drawn, so the art fits every language. Languages: the app's 26 languages that Inno ships (Arabic is right to left); the language dialog shows only when none matches Windows. The welcome and finish texts are written by hand for English, Turkish and Arabic (`[Messages]` with a language prefix); other languages keep Inno's own text. Our own texts are `[CustomMessages]` in the .iss (English default, `tr.` and `ar.` overrides), not `UiText`.

**Tasks (bridge setup).** Desktop icon (off), start with Windows (on for a new install; an upgrade keeps what was chosen), replace the Windows taskbar (only on a profile without settings).

**Uninstall (bridge setup).** Removes the program, the startup entry and the shortcuts, and puts the Windows taskbar back first. It then asks whether to delete `%LOCALAPPDATA%\Dockhaven` too (settings, logs, caches); No is the default, and a silent uninstall never deletes it. When another account is signed in than the one running Setup (all-users install elevated as a different admin), it does not ask or delete, because the folder it would see is not the user's. The Velopack uninstall uses Recovery to restore the taskbar and keeps the settings file (`docs/velopack-notes.md`).

**Rules the bridge's silent update depends on** (set in `installer/Dockhaven.iss`; the code that passed them, `Services/DeElevatedLauncher.cs`, was removed with the Velopack move): `/SP- /SILENT /NORESTART /DOCKHAVENUPDATE=1 /CURRENTUSER|/ALLUSERS /DIR=...`; the `Local\Dockhaven.Update.Setup*` events in `WaitForDockhavenExit`; `AppId` and the uninstall key; `PrivilegesRequiredOverridesAllowed=dialog commandline`.

**Not verified.** No wizard page was looked at on screen and the setup was not run: the notes in `docs/release-1.2.0-notes.md` list what to click through.

## Code signing (1.2.1)

Off until the repository secret `SIGN_COMMAND` exists (a command with `{{file}}`). `tools/pack-velopack.ps1` passes it to `vpk pack --signTemplate`; `tools/sign-files.ps1` signs the Inno bridge's two programs and its setup. The repository variable `SIGNPATH_REQUIRED` makes a missing command or an invalid signature fail the run. Never print the command. A signed file must name its product and version, so `Dockhaven.csproj` generates them for `Dockhaven Recovery.exe`. Tests: `Tests/ReleaseSigningTests.cs` (stand-in command and stand-in vpk). Owner steps and the open SignPath questions: [CODE_SIGNING.md](../CODE_SIGNING.md).
