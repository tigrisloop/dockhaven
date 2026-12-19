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

Run the smoke test in an interactive desktop session with Lite closed. It uses a temporary profile and starts a disposable desktop app. Windows PowerShell 5.1 and PowerShell 7 can run the test. On slow systems or in emulators, pass `-InteractionTimeoutSeconds 90`. The Windows .NET Framework compiler builds the test fixture only. You can move the release EXE to another folder and run it directly.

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
