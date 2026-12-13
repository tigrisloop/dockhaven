# 1.1.5 and 1.1.6 idle baseline

Two 10-minute idle runs on the test PC (Windows 11, 3440 x 1440, the owner's own settings, which include live effects), taken one after the other with `tools/sample-resources.ps1` after a 90-second warm-up. Each CSV row is one sample of Dockhaven and its WebView2 child processes. The 1.1.5 build was compiled from commit `9773b89`; the 1.1.6 build is the release candidate.

| Build | CPU, share of one core | Working set (mean) | Private bytes (mean / end) | Handles (start to end) |
|---|---|---|---|---|
| 1.1.5 | 17.05% | 64.3 MiB | 247.7 / 248.6 MiB | 1256 to 1200 |
| 1.1.6 | 17.62% | 65.2 MiB | 271.8 / 246.3 MiB | 1224 to 1178 |

1.1.6 is +3.3% on CPU and +1.4% on working set, inside the plan's 10% limit. Handles do not grow in either run. The CPU figure is high for both builds because the owner's settings include video and effect rendering, and the PC was also running builds and tests during the runs, so use it only to compare the two builds, not as an absolute number. One run per build: repeat before trusting differences under 5%.
