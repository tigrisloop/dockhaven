# Installer

There is one setup: the Velopack `tigrisloop.Dockhaven-win-Setup.exe` (`tools/pack-velopack.ps1`), self-contained, with no .NET runtime step and no portable zip, portable exe or framework-dependent edition. It takes the default per-user location, with a root launcher and an updatable `current` folder. Uninstall uses Recovery to restore the taskbar and keeps the settings file. See [the implementation and verification notes](../velopack-notes.md).

`installer/taskbar-defaults.json` is embedded in the app (the first-run "replace the taskbar" choice).

**First-run choices.** The setup has no option pages, so the app asks a new user once whether Dockhaven starts at sign-in and replaces the taskbar (`Services/FirstRun.cs`, window in `GlassDialog.cs`, called from `App.OnStartup` after the second-copy check). It asks only an installed copy, right after Setup (Velopack's first run or the `dockhaven-first-run` marker), when none of the settings files exists. It does not ask when a startup entry already exists (the entry carries no argument, so a sign-in start cannot be told from a manual one). Invariant: the call stays before anything that saves settings, or nobody is ever asked. Trap: 1.2.0 never made the call on a normal start, so its installs still carry the marker; their saved settings keep them from being asked. `tools/perf-probe.ps1` seeds a `settings.json` so the question can never wait there.

**Removed in 1.2.1.** The Inno Setup installer, which 1.1.x installs received as their update, and the in-app move from such an install. A 1.1.x install now stays as it is until its owner runs the new setup and uninstalls the old entry.

## Code signing (1.2.1)

Off until the repository secret `SIGN_COMMAND` exists (a command with `{{file}}`). `tools/pack-velopack.ps1` passes it to `vpk pack --signTemplate`; The repository variable `SIGNPATH_REQUIRED` makes a missing command or an invalid signature fail the run. Never print the command. A signed file must name its product and version, so `Dockhaven.csproj` generates them for `Dockhaven Recovery.exe`. Tests: `Tests/ReleaseSigningTests.cs` (stand-in command and stand-in vpk). Owner steps and the open SignPath questions: [CODE_SIGNING.md](../CODE_SIGNING.md).
