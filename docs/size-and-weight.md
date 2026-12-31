# Dockhaven 1.2.0 size and runtime weight

## Package measurements

Measured unsigned win-x64 builds with .NET SDK 10.0.405 and the runtime packs at 10.0.16. The baseline is `1617a6f`, published with `WindowsPortable.pubxml`. Inno Setup compiled the same `Dockhaven.iss` with `/DAppVersion=1.2.0 /DSelfContained=1` for each self-contained build. Sizes are in bytes. Each publish folder contains Dockhaven and its 40,960-byte Recovery helper. The setup also includes the notices and licence files.

| Build | Dockhaven.exe | Publish folder | Setup executable |
|---|---:|---:|---:|
| Baseline | 89,493,926 | 89,534,886 | 84,293,562 |
| Lossless PNG recompression | 89,385,683 | 89,426,643 | 84,207,326 |
| Remove unreachable Big Sur icons | 89,210,346 | 89,251,306 | 84,015,485 |
| Baseline with bundle compression disabled | 190,875,236 | 190,916,196 | 65,155,934 |
| Framework-dependent build with both asset changes | 51,428,099 | 51,469,059 | 23,139,952 |

The two asset changes save 283,580 bytes in the self-contained publish folder and 278,077 bytes in Setup. The framework-dependent comparison used `WindowsLightweight.pubxml` and omitted `/DSelfContained=1` from the ISCC invocation. Its published app contains the same 400 resources as the final self-contained app.

For the compression comparison, pass `-p:EnableCompressionInSingleFile=false` to the baseline publish command and point ISCC at the new folder. The resulting installer saves 19,137,628 bytes and installs an app executable that is 101,381,310 bytes larger. Compare this separately if startup or private memory becomes a higher priority than installed size. Microsoft documents that compressed assemblies must be decompressed into private memory and that uncompressed bundles can map them directly. [Single-file deployment and compression](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file)

## Embedded assets

The inventory comes from the WPF resource table and CLR manifest resources inside the bundled `Dockhaven.dll`. The raw asset sizes below precede bundle compression.

| Resource group | Files before | Files after | Baseline bytes |
|---|---:|---:|---:|
| GoldenGate light and dark art | 112 | 112 | 9,982,422 |
| Language JSON | 37 | 37 | 4,519,272 |
| Azan audio | 1 | 1 | 2,047,391 |
| GoldenGate legacy renditions | 196 | 196 | 1,426,300 |
| Fonts and font licences | 8 | 8 | 1,125,381 |
| Cities data | 1 | 1 | 742,323 |
| Big Sur fallbacks | 44 | 27 | 422,073 |
| GoldenGate index | 1 | 1 | 148,998 |
| Dockhaven PNG icons | 4 | 4 | 39,677 |
| Brand icon data | 1 | 1 | 37,705 |
| Compiled lens shader | 1 | 1 | 1,224 |
| Compiled application XAML | 11 | 11 | 95,766 |

The largest individual assets are the azan audio (2,047,391 bytes), compressed city data (742,323), three Inter font faces (232,040–233,264 each), Tamil JSON (215,280), and the largest themed PNG (190,022). The app and Recovery ICO files are separate PE resources. The shader compilation tool uses the HLSL source to regenerate the bundled shader.

Recompression saved 142,173 raw PNG bytes across 247 files. It kept the original PNG metadata chunks and verified dimensions, decoded pixels and RGBA values. A further 17 Big Sur PNGs were unreachable. The icon loader selects the indexed theme art first, then GoldenGate legacy art for a GoldenGate key. Only remaining keys reach the Big Sur branch. All 112 themed PNGs have index references, and the original PNG inventory contained zero byte-identical files.

## Publish settings and trade-offs

- **ReadyToRun and tiered compilation.** Keep Dockhaven's existing IL publish. Enabling `PublishReadyToRun` adds native code alongside IL and typically grows affected assemblies two to three times. The runtime packs already include precompiled code. Tiered compilation and Quick JIT can reduce time to first use, and Tiered PGO can improve hot code at the cost of profiling and recompilation. Dockhaven already disables Tiered PGO. Test these switches against startup and first-use latency before changing them. They are runtime trade-offs with negligible effect on package size by themselves. [ReadyToRun](https://learn.microsoft.com/dotnet/core/deploying/ready-to-run), [Runtime compilation settings](https://learn.microsoft.com/dotnet/core/runtime-config/compilation)
- **Native bundle and symbols.** Keep `IncludeNativeLibrariesForSelfExtract` so both native WPF and .NET files travel with the EXE. The host extracts required native files to a cache. Leaving them loose changes the folder layout, and the present installer copies only the app and Recovery executables from publish. Keep `DebugType=none` for publish. It already omits PDBs. [Single-file deployment](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file), [C# debug information](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/compiler-options/debug-compiler-option)
- **Trimming and Native AOT.** WPF trimming is disabled by the .NET SDK. Reflection, XAML and native interop make bypassing that guard unsafe. Native AOT requires trimming and has further restrictions on COM and dynamic code. These are unsuitable for this WPF release. [Trimming compatibility](https://learn.microsoft.com/en-us/dotnet/core/deploying/trimming/incompatibilities), [Native AOT limitations](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/)
- **Languages.** `SatelliteResourceLanguages` filters satellite assemblies, separately from the 37 embedded Dockhaven JSON files. The bundle has 13 satellite cultures. Keep them for native WPF UI such as text-box context menus. The app uses the selected culture for formatting and language names. `InvariantGlobalization` would remove culture data and can make named culture creation fail. Keep locale JSON embedded. The app loads the active language, and the bundle already applies compression. Loose JSON adds files to deploy and requires loader and installer changes. [MSBuild satellite resources](https://learn.microsoft.com/en-us/dotnet/core/project-sdk/msbuild-props#satelliteresourcelanguages), [Globalization options](https://learn.microsoft.com/en-us/dotnet/core/runtime-config/globalization)
- **Artwork, fonts and payload duplicates.** Keep original resolutions, font coverage and audio settings. Lossy conversion or lower resolution can change rendering at high DPI. The project includes no SVG files as app resources. The bundle has two copies of the x64 WebView2 loader, each 195,424 bytes before compression. Keep both until the exact publish layout passes a live wallpaper test with a fresh extraction cache. Keep one runtime distribution per installer. Dropping framework DLLs individually risks missing WPF or COM dependencies. [WPF imaging performance](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/optimizing-performance-2d-graphics-and-imaging), [WebView2 distribution](https://learn.microsoft.com/microsoft-edge/webview2/concepts/distribution)
- **Installer compression.** The script already uses `Compression=lzma2/ultra` and `SolidCompression=yes`. Ultra64 doubles the dictionary from 32 MiB to 64 MiB, with higher memory needs and an uncertain gain for an already-compressed payload. `InternalCompressLevel` applies only to Setup's internal structures. A/B test alternative settings against size and installation time before adopting them. [Inno compression](https://jrsoftware.org/inno-setup/documentation/topic_setup_compression.htm), [Solid compression](https://jrsoftware.org/inno-setup/documentation/topic_setup_solidcompression.htm), [Internal compression](https://jrsoftware.org/ishelp/topic_setup_internalcompresslevel.htm)
- **Framework-dependent distribution.** The existing `WindowsLightweight` profile relies on the shared x64 .NET 10 Desktop Runtime. The corresponding installer can fetch that prerequisite if it is missing. The smaller download comes with an internet and installation dependency on a clean machine. The self-contained package remains the offline option. [Deployment choices](https://learn.microsoft.com/en-us/dotnet/core/deploying/)

## Unused runtime files (1.2.1)

The `LeaveOutUnusedRuntimeFiles` target in `Dockhaven.csproj` takes the debugger and crash-dump files out of the runtime pack before `deps.json` is written: `createdump.exe`, `mscordbi.dll`, `mscordaccore*.dll` and `Microsoft.DiaSymReader.Native`, about 4.4 MiB of the installed folder (192.33 MiB without the target and 187.93 MiB with it, the second figure with everything else that changed in between, so read it as approximate). The ribbon, XPS and printing libraries were also taken out for a while and put back: they declare types in WPF's standard XAML namespace, so WPF loads them when it looks a type up by name, and without them opening a menu closed the dock (`Tests/TrimmedRuntimeTests.cs`). Without the debugger files .NET cannot write its own crash dump, and a debugger has to fetch its own copy of the data access library.

## Runtime performance

Package size alone cannot establish startup, idle memory or handle counts. This work did not launch Dockhaven, run its checks, run the installer or execute `tools/perf-probe.ps1`. The probe starts the app and waits for a visible window. The earlier measurements are recorded in [perf-1.2.0.md](perf-1.2.0.md).

- Measure cold first-window time and warm launch separately. Compare several runs for each build with the same settings, display setup and power state. Record private bytes and working set separately, and include WebView2 child processes if live wallpaper is enabled. Use WPR and WPA to identify I/O, JIT and work on the UI thread before deferring it. [WPF startup](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/application-startup-time), [Windows Performance Recorder](https://learn.microsoft.com/windows-hardware/test/wpt/introduction-to-wpr)
- Compare total handles and GDI/USER objects after idle and after repeated open/close cycles. Track event subscriptions, timers, hooks, native objects and WebView2 instances that survive feature shutdown. Keep optional features lazy, decode images to the display size, and release or suspend unused WebView2 views where behavior permits. [WPF object lifetime](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/optimizing-performance-object-behavior), [GetGuiResources](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getguiresources), [WebView2 performance](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/performance)

## Verification and manual handoff

Release build and all 1,372 tests passed after each asset change with a fresh `DOCKHAVEN_DATA` directory. Inspection of the published EXEs found 392 bundle entries at every self-contained stage, all 37 language files, and all expected fonts, audio, shader and XAML resources. Exactly the 17 unreachable Big Sur resource paths disappeared. Each surviving resource kept its bytes between the recompression and removal builds.

An incremental publish retained the removed images in WPF's generated resources. Use a fresh checkout or run `dotnet clean Dockhaven.csproj -c Release -r win-x64` before publishing after asset removal. The final measurements use a clean publish.

1. In an isolated Windows session, launch the before and after builds with the same temporary settings and separate empty native extraction caches. Time the first visible window and repeat a warm launch. Record stabilized private bytes, working set, total handles, GDI objects and USER objects.
2. Switch all 37 languages and open Settings. Check Arabic right-to-left layout, Turkish case handling, Tamil and Bengali glyph coverage, per-locale dates/numbers and native WPF text menus.
3. Inspect the dock and Start grid in light and dark themes at 100% and 150% DPI. Include a GoldenGate theme icon, a legacy GoldenGate icon and a reachable Big Sur fallback such as Edge or VLC. Exercise live glass, Genie, the lens shader, azan playback and WebView2 live wallpaper. Open and close Settings, Start, the switcher and wallpaper views repeatedly and compare handle counts.
4. On a clean Windows VM with networking off, test the self-contained setup in installed and portable modes. Confirm the app, Recovery helper, licence files and existing settings survive an upgrade. Test uninstall separately. If evaluating the framework-dependent setup, repeat with the matching Desktop Runtime present and absent.
