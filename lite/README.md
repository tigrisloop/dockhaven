# Dockhaven Lite 1.2.0

A portable native dock for Windows 10 22H2 and Windows 11, x64. It carries over Dockhaven 1.2.0's core dock behavior in a Rust and Win32 app. Windows supplies the controls and application icons. The dock uses window events to update the app list and uses system colors.

## Use the dock

- Click an item to launch it or restore its running window. A dot marks running apps.
- Right-click an app to pin or unpin it. Use **Dock → Pin an executable** to add a desktop application.
- Use **Dock** to move between the top and bottom of the primary monitor, toggle auto-hide, or use compact buttons.
- When the dock is collapsed, move the pointer to its thin strip. Windows keeps managing the taskbar.
- The first start pins File Explorer. Lite stores its settings in `%LOCALAPPDATA%\Dockhaven Lite\settings.json`.

The pin picker accepts desktop executables. Some packaged Windows apps can appear as running windows even when they have no pinnable executable.

## Build and test

Install Rust for Windows x64 and the native linker and resource compiler for that Rust toolchain. For MSVC, install Visual Studio Build Tools with Desktop development with C++ and a Windows SDK.

```powershell
cd lite
cargo build --release --locked
cargo test --locked
cargo clippy --locked --all-targets -- -D warnings
pwsh -File tests/smoke.ps1 -Exe target/release/dockhaven-lite.exe
```

Run the smoke test in an interactive desktop session with Lite closed. It uses a temporary profile and starts a disposable desktop app. PowerShell 7 runs the test. The Windows .NET Framework compiler builds the test fixture only. You can move the release EXE to another folder and run it directly.

## Low-resource test

On Windows 11 build 26200, the release build ran with affinity limited to one logical CPU and a 64 MiB per-process commit limit. The smoke test checked pin display, app launch, running indicators, restoring a minimized app, clearing the indicator after close, revealing the hidden dock, and clean exit.

| Measure | Result |
| --- | ---: |
| Executable | 1,061,376 bytes |
| Start to visible dock | 133 ms |
| Peak sampled working set over 60 seconds idle | 25.00 MiB |
| Peak sampled private memory over 60 seconds idle | 5.86 MiB |
| Idle CPU, as a percentage of one logical CPU | 0.026% |

The memory limit applied to the dock process. The host ran Windows 11 on its ordinary hardware. Windows 10 runtime, physical low-spec hardware, and secondary-display behavior remain unverified.
