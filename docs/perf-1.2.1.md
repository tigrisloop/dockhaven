# Speed and memory, 1.2.1

Measured with `tools/perf-probe.ps1` (fresh profile, 2 minutes warm-up, 60 s idle), Windows 11, 16 logical cores.

| Build | Settings | Cold start | Private memory | Working set | CPU average | GPU average | Handles | GDI objects |
|---|---|---|---|---|---|---|---|---|
| 1.2.0, release gate | default | 1.42 s | 160.8 MiB | 31.7 MiB | - | - | - | 166 |
| 1.2.0, start of 1.2.1, full gate | default | 1.50 s | 209.5 MiB | 132 MiB | 0.13% | 0.11% | 1166 | 183 |
| 1.2.0, start of 1.2.1, quiet PC | default | 1.44 s | 247.6 MiB | 27.6 MiB | 0.03% | 0.00% | 1152 | 182 |
| 1.2.0, start of 1.2.1, quiet PC | all features | 1.38 s | 208.7 MiB | 145 MiB | 0.19% | 0.21% | 1181 | 190 |

Private memory and working set swing between runs of the same build (160 to 248 MiB and 28 to 132 MiB here). A single run that is worse is repeated before it counts as a regression.

## Hot corners: how often the pointer is read (F20)

1.2.0 read the pointer every 50 ms while hot corners were on. 1.2.1 reads it every 50 ms within 200 screen pixels of a corner that has an action (and while the Quick Note tile stands), and every 200 ms elsewhere. Off still means no timer.

Measured in the test host, not in the released app: the host's own `Tick` driven by a dispatcher timer for 60 s per row, one corner set to Quick Note, process CPU time, 16 logical cores, a PC that was not quiet.

| Timer | Ticks in 60 s | CPU in 60 s, first round | CPU in 60 s, second round |
|---|---|---|---|
| none | 0 | 1375 ms (includes start-up work) | 31 ms |
| 200 ms (away from the corners) | about 290 | 469 ms | 63 ms |
| 50 ms (near a corner, and 1.2.0 everywhere) | about 958 | 453 ms | 359 ms |

The first round is disturbed by start-up work and shows no difference. In the second, 50 ms costs about 0.6% of one core and 200 ms about 0.1%. Process CPU time comes in steps of 15.6 ms, so these are rough figures. The price of the slow pace is that a pointer thrown into a corner can be seen up to 200 ms later than in 1.2.0, before the hold time starts.
