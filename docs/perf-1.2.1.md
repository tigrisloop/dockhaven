# Speed and memory, 1.2.1

Measured with `tools/perf-probe.ps1` (fresh profile, 2 minutes warm-up, 60 s idle), Windows 11, 16 logical cores.

| Build | Settings | Cold start | Private memory | Working set | CPU average | GPU average | Handles | GDI objects |
|---|---|---|---|---|---|---|---|---|
| 1.2.0, release gate | default | 1.42 s | 160.8 MiB | 31.7 MiB | - | - | - | 166 |
| 1.2.0, start of 1.2.1, full gate | default | 1.50 s | 209.5 MiB | 132 MiB | 0.13% | 0.11% | 1166 | 183 |
| 1.2.0, start of 1.2.1, quiet PC | default | 1.44 s | 247.6 MiB | 27.6 MiB | 0.03% | 0.00% | 1152 | 182 |
| 1.2.0, start of 1.2.1, quiet PC | all features | 1.38 s | 208.7 MiB | 145 MiB | 0.19% | 0.21% | 1181 | 190 |

Private memory and working set swing between runs of the same build (160 to 248 MiB and 28 to 132 MiB here). A single run that is worse is repeated before it counts as a regression.
