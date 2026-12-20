# Dockhaven Lite 1.2.0

A native x64 dock for Windows. The compatibility build targets Windows 7 SP1, 8, 8.1, 10, and 11. See the test results below for verified editions. It carries over Dockhaven 1.2.0's core dock behavior in a Rust and Win32 app. Windows supplies the controls and application icons. The dock uses window events to update the app list and uses system colors.

## Use the dock

- Click an item to launch it or restore its running window. A dot marks running apps.
- Right-click an app to pin or unpin it. Use **Dock → Pin an executable** to add a desktop application.
- Use **Dock** to move between the top and bottom of the primary monitor, toggle auto-hide, or use compact buttons.
- When the dock is collapsed, move the pointer to its thin strip. Windows keeps managing the taskbar.
- The first start pins File Explorer. Lite stores its settings in `%LOCALAPPDATA%\Dockhaven Lite\settings.json`.

The pin picker accepts desktop executables. Some packaged Windows apps can appear as running windows even when they have no pinnable executable.

## Build and test

Build the compatibility executable with Rust 1.77.2 and an x64 MinGW-w64 toolchain with GCC and windres on PATH. Rust 1.78 raised the standard Windows targets to Windows 10. The pinned Cargo lockfile keeps the dependencies compatible with the older compiler.

```powershell
rustup toolchain install 1.77.2-x86_64-pc-windows-gnu --profile minimal
cargo +1.77.2-x86_64-pc-windows-gnu build --release --locked --manifest-path lite/Cargo.toml --target-dir lite/target/legacy
cargo +1.77.2-x86_64-pc-windows-gnu test --locked --manifest-path lite/Cargo.toml
ISCC.exe installer/Dockhaven-Lite.iss
```

If Cargo 1.77 rejects a newer Git index format, copy the Lite source directory outside the checkout and build it there. Pass `/DLiteExe=<full path to dockhaven-lite.exe>` to ISCC to package that build.

Setup installs per user and adds a Start menu shortcut. The optional desktop shortcut is off by default. The installer and portable EXE use the same Lite settings folder. Uninstall preserves settings.

Run `lite/tests/smoke.ps1` for a portable build or `lite/tests/installer-smoke.ps1` with `-Setup` and `-Exe` for install, runtime, reinstall, and uninstall checks. Use an interactive desktop test account with no existing Lite installation. On slow systems or in emulators, pass `-InteractionTimeoutSeconds 90`.

## Low-resource test

On Windows 11 build 26200, the release build ran with affinity limited to one logical CPU and a 64 MiB per-process commit limit. The smoke test checked pin display, app launch, running indicators, restoring a minimized app, clearing the indicator after close, revealing the hidden dock, and clean exit.

| Measure | Result |
| --- | ---: |
| Executable | 1,061,376 bytes |
| Start to visible dock | 133 ms |
| Peak sampled working set over 60 seconds idle | 25.00 MiB |
| Peak sampled private memory over 60 seconds idle | 5.86 MiB |
| Idle CPU, as a percentage of one logical CPU | 0.026% |

The memory limit applied to the dock process. The host ran Windows 11 on its ordinary hardware. Physical low-spec hardware and secondary-display behavior remain unverified.

## Windows 10 with 2 GiB RAM

The portable release passed the smoke test in an offline QEMU guest running Windows 10 Pro 22H2, build 19045, from the Windows X-Lite Optimum 10 Pro v6 Defender On image. The guest had two virtual CPUs and exactly 2 GiB of configured RAM. Windows reported 2,096,628 KiB of visible RAM and about 1.16 GiB free before the test. The dock also ran with affinity to one guest logical CPU and a 64 MiB process commit cap.

The dock launched and restored the test app, updated its running indicator, revealed from auto-hide, and exited cleanly. Over 61 seconds idle, the sampled working set peaked at **23.01 MiB** and private memory at **4.84 MiB**. Startup to visible dock took **2.57 seconds** under software emulation. The first attempt reached the test app after the 10-second harness deadline. The passing run used a 90-second interaction timeout. The stock Windows 10 verification is recorded below.

Tested release SHA-256 `2BCF9D7BB50734A70AEF8E338E597BC756E034CD06DF14FD5B56903B9A6FBAC1`.

## Stock Windows 10 with 2 GiB RAM

The same portable release passed the smoke test on an offline QEMU guest with an unmodified Microsoft Windows 10 Enterprise Evaluation 22H2 x64 installation, build 19045. The ISO matched Microsoft's published SHA-256. Windows Setup used extra RAM, then the guest shut down and booted with exactly **2 GiB of RAM and two virtual CPUs** for the test. Windows reported 2,096,628 KiB of visible RAM and about **800 MiB free** before the run. The test also limited the dock process to one guest logical CPU and a 64 MiB commit cap.

Pin display, launch, running indicators, restore, close, auto-hide reveal, and clean exit all passed. Over 60.4 seconds idle, the dock peaked at **22.51 MiB working set** and **4.80 MiB private memory**. The dock appeared in **5.05 seconds** under software emulation. Physical 2 GiB systems remain untested.

Microsoft ISO SHA-256 `EF7312733A9F5D7D51CFA04AC497671995674CA5E1058D5164D6028F0938D668`.

## Windows 11 IoT Enterprise LTSC with 2 GiB RAM

The same portable executable passed on an offline QEMU guest running Microsoft Windows 11 IoT Enterprise LTSC 2024 Evaluation x64 (24H2, build 26100). Setup used 8 GiB. The guest shut down and booted with exactly **2 GiB of RAM and two virtual CPUs** for testing. Windows reported 2,096,628 KiB visible and about 659 MiB free before the run. The test also limited the dock to one guest logical CPU and 64 MiB of process commit.

Pin display, app launch and restore, running indicators, auto-hide reveal, and clean exit passed. Over 60.3 seconds idle, peak sampled working set was **24.45 MiB**, peak sampled private memory was **4.79 MiB**, and CPU averaged **0.052% of one logical CPU**. The dock appeared in **6.17 seconds** under software emulation. Physical hardware and other Windows 11 editions at 2 GiB remain untested.

The evaluation ISO came from Microsoft. The downloaded build 26100.1742 matched the SHA-256 recorded by Ventoy for that file. Microsoft's verification PDF lists a different hash.

## Compatibility installer verification

The x64 setup and portable executable share the same application payload. Verified install, exact payload, Start menu shortcut, app launch and restore, running indicators, auto-hide, clean exit, reinstall, uninstall, and settings retention on these systems.

| Windows edition | Build | VM memory | Result |
| --- | --- | --- | --- |
| Windows Embedded Standard 7 SP1 Evaluation | 7601 | 4 GiB | Passed |
| Windows Embedded 8 Standard Evaluation | 9200 | 2 GiB | Passed |
| Windows 8.1 Enterprise Evaluation | 9600 | 4 GiB | Passed |
| Windows 10 Enterprise Evaluation 22H2 | 19045 | 2 GiB | Passed |
| Windows 11 IoT Enterprise LTSC 2024 Evaluation | 26100 | 2 GiB | Passed |

Windows 7 and 8 were verified on the listed Embedded editions. Standard desktop editions of Windows 7 and 8 and 32-bit Windows were outside the tested set.

A static check also resolved the installer and portable EXE direct imports against the Windows Embedded Standard 7 SP1 guest DLLs.

## Repeat testing for each build

Keep the installed Windows images available for future release checks. On the maintainer's Windows test machine, the lab at `D:\Dockhaven-Lite-VM-Lab` prepares new Lite artifacts and boots Windows 7 SP1, 8, 8.1, 10, 10 X-Lite, and 11 from separate overlays. Use its README for the commands and save the per-guest result with each build.
