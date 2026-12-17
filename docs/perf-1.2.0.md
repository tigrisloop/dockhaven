# Performance 1.1.9 and 1.2.0 (`tools/perf-probe.ps1`)

One PC (this dev machine), published portable build, fresh profile, 120 s warm-up, then 60 s idle. Defaults only (the "all features on" run needs `docs/baseline/all-features-settings.json`, not made). One run each: differences under 5% are noise.

| | 1.1.9 | 1.2.0 | change |
|---|---|---|---|
| Cold start to first window | 3163 ms | 3114 ms | -2% |
| Private bytes | 327.5 MB | 298.1 MB | -9% |
| Working set | 130.4 MB | 125.2 MB | -4% |
| CPU average / peak | 1.67% / 3.32% | 1.02% / 1.95% | lower |
| GPU average / peak | 5.26% / 7.65% | 4.16% / 6.39% | lower |
| Handles / GDI objects | 1488 / 125 | 1205 / 133 | |
| Portable folder | 76 MB | 74.2 MB | -2.3 MB (azan re-encoded to AAC mono 64 kbps, same length) |

Done from the Phase 1 list: L3 azan re-encode, L4 no more WMI polling (the USB watcher scans only after Windows reports a device change), L5 (part: the island tick, hot-corner timer and audio badge reads skip work while the session is locked; display-off and the other 180 timers are not covered), L8 (part: the wallpaper page is suspended and set to low memory while paused by lock, display off, full screen or battery saver; one WebView2 environment per display was not changed), display-off pause (power setting notification), L10 budget (`docs/baseline/budget.json`).
Not done: L2 framework-dependent installer, language/font subsetting, L5 shared clock, L6 less blur and shadow, L7 icon decode size, L9 EcoQoS. Idle GPU is 4% (target "near 0%") and the download did not shrink much: targets missed by a wide margin. Nothing here was measured with Windows Performance Recorder.
