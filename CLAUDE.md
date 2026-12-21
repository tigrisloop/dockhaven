# Dockhaven (WPF, C#, .NET 10, net10.0-windows10.0.19041.0)

## Commands
- Build: `dotnet build -c Release`
- One test file: `dotnet test Tests/Dockhaven.Tests.csproj -c Release --filter "FullyQualifiedName~<ClassName>"`
- All tests: `dotnet test Tests/Dockhaven.Tests.csproj -c Release`
- Languages: `python tools/check_lang.py`
- Installer payload publish: `dotnet publish -c Release -p:PublishProfile=WindowsInstaller -o publish`
- Gate: `powershell -NoProfile -File tools/release-gate.ps1 -Quick` or `-Full`
- Perf: `tools/perf-probe.ps1 -Baseline | -Compare`

## Conventions
- Every user string goes through UiText (tr, en, ar by hand; others via tools/translate.py).
- Every launch goes through ShortcutPolicy.Allowed.
- Every new setting goes into SettingsBackup (no private data) and loads safely from old files.
- No new NuGet package. No injection into other processes.
- A feature that is off costs nothing: no timers, hooks, listeners, threads.
- Read docs/wiki/index.md and docs/release-<version>-notes.md before work; update both after.
- Release job rules: /dockhaven-release.

## Gotchas
- `Dockhaven.exe --check` opens real windows and moves real windows. NEVER run it against the running dock. It runs on a throw-away data folder by itself; scripts point `DOCKHAVEN_DATA` at a temp folder. The `LOCALAPPDATA` variable does NOT move the settings (.NET reads the Windows known folder): before 2026-12-17 checks, probes and tests silently overwrote the real settings. Tests and checks must never touch %LOCALAPPDATA%\Dockhaven.
- Git: never commit to main, never tag, never push without being asked.
