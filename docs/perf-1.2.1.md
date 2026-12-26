# Speed and memory, 1.2.1

Measured with `tools/perf-probe.ps1` (fresh profile, 2 minutes warm-up, 60 s idle), Windows 11, 16 logical cores.

| Build | Settings | Cold start | Private memory | Working set | CPU average | GPU average | Handles | GDI objects |
|---|---|---|---|---|---|---|---|---|
| 1.2.0, release gate | default | 1.42 s | 160.8 MiB | 31.7 MiB | - | - | - | 166 |
| 1.2.0, start of 1.2.1, full gate | default | 1.50 s | 209.5 MiB | 132 MiB | 0.13% | 0.11% | 1166 | 183 |
| 1.2.0, start of 1.2.1, quiet PC | default | 1.44 s | 247.6 MiB | 27.6 MiB | 0.03% | 0.00% | 1152 | 182 |
| 1.2.0, start of 1.2.1, quiet PC | all features | 1.38 s | 208.7 MiB | 145 MiB | 0.19% | 0.21% | 1181 | 190 |

Private memory and working set swing between runs of the same build (160 to 248 MiB and 28 to 132 MiB here). A single run that is worse is repeated before it counts as a regression.

## After wave 1 (2026-12-25)

The usual run of the wave 1 build was over two limits: cold start 2.04 s with default settings (limit 1.82 s) and 360 MB private memory with all features (limit 305 MB). Other work ran on the PC during it, so 1.2.0 and the wave 1 build were measured again in turns, once in each order, with a shorter warm-up (45 s) and sample (20 s):

| Build | Settings | Cold start | Private memory | Working set | CPU average | GPU average |
|---|---|---|---|---|---|---|
| 1.2.0 | default | 1.82 / 1.85 s | 272 / 272 MB | 71 / 62 MB | 0.30 / 0.17% | 0.03 / 0.00% |
| wave 1 | default | 1.92 / 1.95 s | 331 / 282 MB | 67 / 40 MB | 0.03 / 0.02% | 0.00 / 0.00% |
| 1.2.0 | all features | 1.82 / 1.78 s | 265 / 261 MB | 67 / 51 MB | 0.21 / 0.20% | 0.13 / 0.14% |
| wave 1 | all features | 1.72 / 1.80 s | 251 / 257 MB | 46 / 28 MB | 0.04 / 0.04% | 0.00 / 0.01% |

Idle CPU is lower than in 1.2.0 in every run. With default settings the start was 0.1 s slower in both runs and memory higher in both; with all features neither was. 1.2.0 itself was slower on this day than on Dec 23 (1.44 s). To watch at the next measurement, after wave 3.

## UI hang watchdog (fix 10)

The one thing in the dock that polls. Every 250 ms a background thread queues one empty piece of work on the window
thread; while the session is locked or the display is off the thread is asleep and nothing wakes it.

Measured by `UiWatchdogTests.One_check_is_very_little_work` (20 000 checks in a tight loop, so a check at 4 a second,
with cold caches, can cost more):

| Per check | Measured |
|---|---|
| Watchdog thread | 7 to 13 us, 360 bytes allocated |
| Until the window thread has answered | 36 to 56 us |

Four checks a second are then about 0.2 ms of each second (0.02% of one core) and 5 MB of short-lived objects an hour,
with four extra wake-ups a second on each of the two threads. The idle CPU of the running dock has not been measured
with the watchdog in it: run `tools/perf-probe.ps1 -Compare`. If it got worse, raise `UiWatchdog.CheckMs`.
