# Dockhaven 1.1.6 test report

Implementation is in progress. The installed baseline is 1.1.5 at commit `9773b89`.

## Baseline on the test PC

Windows 11 Pro build 26200, 16 logical processors, plugged into AC power. The desktop suite reported one active 3440 × 1440 display at 200% scaling. Windows reported 240 Hz on the active display adapter.

| Build | Check | Expected | Observed | Result |
|---|---|---|---|---|
| 1.1.5 | Installed executable with `--check-updater` | Asset selection, digest checks and corrupt-download rejection | Updater self-check passed | Pass |
| 1.1.5 | Installed executable with `--check` and its isolated settings | Core desktop workflows on the active display | Desktop suite reached `PASS all checks.` | Pass |
| 1.1.5 | Elevated Alt+Tab | Can switch to and from a real elevated window | The suite needed a second external window and skipped this case | Blocked |
| 1.1.5 | MET Norway backup weather | Sensible report with hourly and daily data | 14.6 °C, seven hourly values and seven daily values in the existing test | Pass |
| 1.1.5 | Open-Meteo request used by WeatherService for Amarah | Report for the expected time zone | Asia/Baghdad, 13.7 °C, 168 hourly and seven daily values | Pass for provider request |
| 1.1.5 | First resource sampler run with current desktop settings | Timestamped CPU, memory, handle and GPU readings | Four rows over 11.6 seconds. Dockhaven averaged 2.4% of one logical core. Final readings were 39.2 MiB working set, 721.7 MiB private memory and 1,591 handles. The current setup uses snow effects. | Pass for sampler |

The desktop suite’s 10-second idle probe reported 45.31% of one logical core and 24 ms for its latency probe. These short readings describe different workloads. The controlled ten-minute run and repeat measurements remain open.

The preference files and Windows startup entries were copied to a local backup before testing. The existing 1.1.5 installation is available for comparison.

## Phase A candidate

The first integrated 1.1.6 build passed 282 Release unit tests and the Windows desktop suite. The language checker found zero problems in 37 files. The ten-second desktop probe reported 22.03% of one logical core and 24 ms for its latency probe. Repeat the measurement under controlled settings before attributing the difference to code.

The early candidate built as a self-contained portable folder with Recovery and compiled with Inno Setup. The packaged 1.1.6 updater check passed, and a bad helper invocation exited with an error while installed 1.1.5 stayed running. A separate build with the local update fixture also compiled.

| Item | Required evidence | Status |
|---|---|---|
| F01–F02 performance and stability | Controlled baseline, repeatable defects, comparison after fixes and the final stability run | Baseline started |
| F03 elevated updates | Standard-user handoff and one real upgrade between isolated test builds | Automated checks passed on the early candidate. A real elevated update between the two QA builds remains open. |
| F04 wallpaper and desktop input | Pause survives settings refresh, Resume reattaches the video, and real desktop input works after Pause | Candidate window lifecycle check passed. Manual input checks and diagnosis remain open. |
| F05 prayer refresh | Unit checks and offline/reconnect verification on the desktop | Unit and existing prayer smoke checks passed. A real offline-to-online transition remains open. |
| F06 weather | Reproduce a specific symptom or record the workflows checked | Backup provider smoke check and primary provider request passed. Offline recovery and the reported symptom still need evidence. |
| F07 top apps | Sampling tests and CPU/RAM comparison with Task Manager | Sampling tests passed. The Task Manager comparison remains open. |
