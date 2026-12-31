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

## After wave 3 (2026-12-26)

Both builds in turns, once in each order, 45 s warm-up, 20 s sample:

| Build | Settings | Cold start | Private memory | Working set | CPU average | GDI objects |
|---|---|---|---|---|---|---|
| 1.2.0 | default | 1.82 / 1.82 s | 258 / 258 MB | 65 / 52 MB | 0.15 / 0.22% | 172 / 170 |
| wave 3 | default | 1.86 / 1.88 s | 268 / 306 MB | 25 / 30 MB | 0.01 / 0.03% | 162 / 162 |
| 1.2.0 | all features | 1.73 / 1.73 s | 258 / 261 MB | 53 / 57 MB | 0.12 / 0.20% | 166 / 180 |
| wave 3 | all features | 1.78 / 1.75 s | 307 / 304 MB | 26 / 26 MB | 0.04 / 0.04% | 223 / 223 |

Every number is inside the limits of `docs/baseline/budget.json` with the allowance of the probe (start 1.92 s, memory 320 MB,
238 GDI objects with all features). The start is 0.02 to 0.06 s slower than 1.2.0. With all features on the dock holds about
45 MB and 50 GDI objects more than 1.2.0; 1.2.0 ignores the switches of the new features, so this is what those features cost
together (which one costs most was not measured). The own file name index is off in this run. To watch after wave 5: with all
features there are about 13 MB and 15 GDI objects left to the limit.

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
with four extra wake-ups a second on each of the two threads.

Measured on 2026-12-26 in the running dock (release build of wave 2, and the same code without the watchdog; one run each,
then again in the other order, 45 s warm-up, 20 s sample):

| Build | Settings | CPU average | Cold start |
|---|---|---|---|
| with the watchdog | default | 0.01 / 0.01% | 1.86 / 1.79 s |
| without | default | 0.24 / 0.23% | 1.85 / 1.76 s |
| with the watchdog | all features | 0.02 / 0.03% | 1.73 / 1.67 s |
| without | all features | 0.25 / 0.07% | 1.67 / 1.65 s |

The watchdog did not raise the idle CPU in any run, so `UiWatchdog.CheckMs` stays at 250. Why the build without it used more was
not looked into; its program file was new on this PC.

## Hot corners: how often the pointer is read (F20)

1.2.0 read the pointer every 50 ms while hot corners were on. 1.2.1 reads it every 50 ms within 200 screen pixels of a corner that has an action (and while the Quick Note tile stands), and every 200 ms elsewhere. Off still means no timer.

Measured in the test host, not in the released app: the host's own `Tick` driven by a dispatcher timer for 60 s per row, one corner set to Quick Note, process CPU time, 16 logical cores, a PC that was not quiet.

| Timer | Ticks in 60 s | CPU in 60 s, first round | CPU in 60 s, second round |
|---|---|---|---|
| none | 0 | 1375 ms (includes start-up work) | 31 ms |
| 200 ms (away from the corners) | about 290 | 469 ms | 63 ms |
| 50 ms (near a corner, and 1.2.0 everywhere) | about 958 | 453 ms | 359 ms |

The first round is disturbed by start-up work and shows no difference. In the second, 50 ms costs about 0.6% of one core and 200 ms about 0.1%. Process CPU time comes in steps of 15.6 ms, so these are rough figures. The price of the slow pace is that a pointer thrown into a corner can be seen up to 200 ms later than in 1.2.0, before the hold time starts.

## After wave 4 and the release reviews (2026-12-30)

1.2.0 and 1.2.1 in turns, both orders, 45 s warm-up, 20 s sample, one run each (`tools/perf-probe.ps1 -Compare`).

| Build | Order | Settings | Cold start | Private memory | Working set | GDI objects |
|---|---|---|---|---|---|---|
| 1.2.0 | first | default | 1596 ms | 251 MB | 53 MB | 156 |
| 1.2.1 | second | default | 1721 ms | 237 MB | 43 MB | 160 |
| 1.2.1 | first | default | 1698 ms | 232 MB | 37 MB | 160 |
| 1.2.0 | second | default | 2547 ms | 262 MB | 39 MB | 155 |
| 1.2.0 | first | all features | 1509 ms | 214 MB | 56 MB | 169 |
| 1.2.1 | second | all features | 1595 ms | 331 MB | 32 MB | 243 |
| 1.2.1 | first | all features | 1627 ms | 345 MB | 31 MB | 242 |
| 1.2.0 | second | all features | 2548 ms | 222 MB | 78 MB | 189 |

The last 1.2.0 round started unusually slowly in both rows, so something else ran on the PC then.

- Default settings: 1.2.1 is within the limits and no worse than 1.2.0 in memory, processor and handles. Start in the clean round was 0.1 s slower.
- All features on: 1.2.1 uses more than the limits set on 1.2.0 (about 120 MB of private memory and 60 to 75 GDI objects more than 1.2.0 with everything on; limits 320 MB and 238). "All features" means many more in 1.2.1: every new switch is on, with its windows and listeners. A feature that is off costs nothing. The limits were not raised.

## The "120 MB more" was a measuring error (2026-12-30)

The table above took **one** reading of private memory, on the compressed single-file build. Private memory moves by up
to 100 MB within seconds, and nearly all of that movement is graphics-driver memory (write-combined pages), in 1.2.0 as
well. The app's own data stays at 70 to 80 MB and the .NET heap at about 15 MB, with every switch on or off.

Measured again on the folder build that the installer ships, 20 readings a run, three runs each in turns, median:

| Build | Settings | Private memory | GDI objects |
|---|---|---|---|
| 1.2.0 | default | 222 MB | 176 |
| 1.2.1 | default | 222 MB | 171 |
| 1.2.0 | all features | 240 MB | 180 |
| 1.2.1 | all features | 231 MB | 225 |

So 1.2.1 holds no more memory than 1.2.0. What the new features do add is window objects. `tools/perf-probe.ps1` now
reports the median of its 60 one-second readings.

### Screen corners in Rust

The four corner windows of each display are now plain layered windows from `native/` (13 KB DLL). Same method, two runs
each, lower of the two:

| Settings | Private memory | GDI objects |
|---|---|---|
| default | 174 MB | 162 |
| only screen corners | 173 MB | 164 |
| all features | 200 MB | 185 |

With the old WPF corner windows, "only screen corners" held 33 GDI objects more than default, and "all features" 225.
The default row moved by 48 MB between the two sessions with no change to it, so compare rows of one session only.

### The finished build (2026-12-31)

The tables above were measured before the last features were merged. The speed probe of the release gate, private
memory, on separate full runs:

| Settings | Runs | 1.2.0 (the session above) |
|---|---|---|
| default | 171, 160, 208 and 204 MB | 222 MB |
| all features | 251, 254 and 261 MB | 240 MB |

These are not a side-by-side comparison. With default settings the finished build holds no more than 1.2.0. With every
feature on, which now includes the new ones, it holds about 10 to 20 MB more, so "no more than 1.2.0" above no longer
holds for that row.

### Drawing without the graphics card (tried, not shipped)

With `RenderOptions.ProcessRenderMode = SoftwareOnly` the same build held 127 MB with default settings and with all
features (50 to 70 MB less), with no more idle processor use. Animation smoothness and processor use while things move
were not measured. It stays as it is unless Abbas wants it as a switch.
