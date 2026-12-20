# Dockhaven Lite 1.2.0

A native x64 dock for Windows 10 and 11. It carries over Dockhaven 1.2.0's core dock behavior in a Rust and Win32 app. Windows supplies the controls and application icons. The dock uses window events to update the app list and uses system colors.

## Use the dock

- Click an item to launch it or restore its running window. A dot marks running apps.
- Right-click an app to pin or unpin it. Use **Dock → Pin an executable** to add a desktop application.
- Use **Dock** to move between the top and bottom of the primary monitor, toggle auto-hide, or use compact buttons.
- When the dock is collapsed, move the pointer to its thin strip. Windows keeps managing the taskbar.
- The first start pins File Explorer. Lite stores its settings in `%LOCALAPPDATA%\Dockhaven Lite\settings.json`.

The pin picker accepts desktop executables. Some packaged Windows apps can appear as running windows even when they have no pinnable executable.

## Build and test

Build with stable Rust and the x64 Windows SDK or MinGW-w64 tools. For a GNU build, put GCC and windres on PATH and select Rust's x64 Windows GNU toolchain.

```powershell
cargo build --release --locked --manifest-path lite/Cargo.toml
cargo test --locked --manifest-path lite/Cargo.toml
ISCC.exe installer/Dockhaven-Lite.iss
```

Setup installs per user and adds a Start menu shortcut. The optional desktop shortcut is off by default. Uninstall preserves settings.

Run `lite/tests/smoke.ps1` for a standalone compatibility build or `lite/tests/installer-smoke.ps1` with `-Setup` and `-Exe` for install, runtime, reinstall, and uninstall checks. Use an interactive desktop test account with no existing Lite installation. On slow systems or in emulators, pass `-InteractionTimeoutSeconds 90`.

## Windows testing

Run the installer and dock smoke checks on the stock Windows 10 and Windows 10 X-Lite guests with 2 GiB of RAM, then on the physical Windows 11 host. On the maintainer's PC, the VM workflow is in `D:\Dockhaven-Lite-VM-Lab`. Use an isolated test profile on the Windows 11 host and save its report with the VM logs for each build.
