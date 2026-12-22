# Performance 1.1.9 and 1.2.0 (`tools/perf-probe.ps1`)

One PC (this dev machine), published build (the setup's payload), fresh profile, 120 s warm-up, then 60 s idle. Defaults only (the "all features on" run needs `docs/baseline/all-features-settings.json`, not made). One run each: differences under 5% are noise.

| | 1.1.9 | 1.2.0 | change |
|---|---|---|---|
| Cold start to first window | 3163 ms | 3114 ms | -2% |
| Private bytes | 327.5 MB | 298.1 MB | -9% |
| Working set | 130.4 MB | 125.2 MB | -4% |
| CPU average / peak | 1.67% / 3.32% | 1.02% / 1.95% | lower |
| GPU average / peak | 5.26% / 7.65% | 4.16% / 6.39% | lower |
| Handles / GDI objects | 1488 / 125 | 1205 / 133 | |
| Publish folder | 76 MB | 74.2 MB | -2.3 MB (azan re-encoded to AAC mono 64 kbps, same length) |

## Final numbers on true defaults (2026-12-17, after the data-folder fix)

The earlier probe runs used the real dock's settings (the LOCALAPPDATA variable did not isolate the profile). Re-measured on a fresh default profile with `DOCKHAVEN_DATA`, one run: cold start 1691 ms, private 233.6 MB, working set 102 MB, CPU 0.43% avg / 4.98% peak, GPU 0.26% avg / 0.63% peak, 23 threads, 152 GDI objects, installer 69 MB. This is the new budget (`docs/baseline/budget.json`). The 1.1.9 column below was also measured on the real profile, so treat the comparison as rough.

## Phase 1 finished (branch v120-phase1c)

Same method, same PC, one run (`artifacts/gate/perf-last.json`; the PC was quiet, so treat small differences as noise):

| | 1.1.9 | 1.2.0 before | 1.2.0 now |
|---|---|---|---|
| Cold start | 3163 ms | 3114 ms | 2068 ms |
| Private bytes | 327.5 MB | 298.1 MB | 293 MB |
| Working set | 130.4 MB | 125.2 MB | 61.7 MB |
| CPU average / peak | 1.67% / 3.32% | 1.02% / 1.95% | 0.13% / 0.59% |
| GPU average / peak | 5.26% / 7.65% | 4.16% / 6.39% | 0.35% / 0.44% |
| Threads | | 21 | 20 |
| Installer | 69 MB | 69.2 MB | 69 MB offline setup kept (Abbas's choice); the 11 MB framework-dependent option was removed on 2026-12-21 |

Cause of the idle cost: the live dock glass copied the screen under the dock, shrank it, blurred it and built a new brush 8 times a second for ever. It now compares the copied pixels (plus the dock's size and place) and does nothing when they are the same.
Working set dropped far more than private bytes: the 10 s deferred start leaves the WMI listener and the memory saver out of the first two minutes, and the dock no longer holds new glass frames; do not read it as a promise for a busy day.

Done: L2 (installer), L3 (azan, fonts subset with a test, language files already read one at a time), L4, L5 (lock/display-off pause), L6 (animations off with Windows' setting; the real GPU cost was the glass), L7 (icon and sheet decode sizes; caches were already capped), L8 (wallpaper suspend), L9 (EcoQoS for background work and for the whole program while paused or on battery saver; 10 s deferred start), L10 (budget `docs/baseline/budget.json`).
Not done: shared clock service, shadow/blur replacement, the 50-time open/close leak check, WPR traces. Idle GPU is near 0% as targeted.

## 2026-12-22: the owner's settings on a 3440x1440, 240 Hz screen at 200%

The numbers above came from a quiet test setup. With his settings (flip clock with seconds, system rings, live glass) the dock still used a fifth of a core. Measured with one core = 100%, dock effect off, other builds running on the PC; every part switched off in turn inside one run:

| | CPU | render thread | GPU |
|---|---|---|---|
| Before, everything on | 27.7% | 16.9% | 2.7% |
| Before, without the dock's shadow | 12.7% | 7.2% | |
| After, everything on (same kind of run) | 3.3% | 1.4% | 0.2% |
| After, clock off | 4.5% (start-up work still running) | 1.4% | |
| After, clock and rings off | 0.8% | | |
| After, 28 to 48 s after start | 4.5% | 3.1% | 0.2% |

Back to back with `perf-run.ps1` (dock effect off, everything else as he has it, 9 to 49 s after start):

| | CPU | GPU | private memory |
|---|---|---|---|
| Before (4135961) | 14.9% | 2.3% | 279 MB |
| After (2544807) | 4.1% | 0.2% | 265 MB |

- **Shadow.** A `DropShadowEffect` on `DockSurface` made WPF blur the whole 3440 px dock again for each frame of the clock's flip (WPF follows the screen's rate, 240 Hz here; the frames themselves were not counted). `Controls/SurfaceShadow.cs` draws it once and caches it. Never put an Effect on something that contains a clock or a ring.
- **Live glass** copied the dock itself (61 of 61 looks were "changed" while the clock ran, 0 of 60 with it off). See `ScreenGlass.Behind`. A window that changes ten times a second behind the dock costs about 10% of a core on a background thread; one that stands still about nothing.
- **nvidia-smi** took 47 ms of processor time every two seconds in a process of its own, so no measurement of Dockhaven showed it. `Services/NvidiaMemory.cs` asks the driver library in microseconds.
- **Memory.** 330 s with his settings and 60 windows opened and closed: private bytes 313 MB before, about 400 MB during, 306 MB after; managed heap 21.5 MB before and 21.3 MB after; GDI 94 to 90, USER 62 to 61. The hump comes from neither the managed heap nor icon loading (1200 loads off screen stayed at 68 to 77 MB). The installed 1.2.0 was once seen at 574 MB after 2.5 hours; the cause is not known. The old glass is not a proven one: 6000 of its pictures made in a row (not on a visible dock) left nothing behind (95 MB before, 97 MB after), and 400 of the new ones neither. A run of several hours is still to be done.
- What is left is mostly the flip clock: its animation follows the screen's rate. `Timeline.SetDesiredFrameRate(animation, 30)` in `ClockLookView.FlipCell` should lower it further (not tried).

## Merged build, quiet PC (2026-12-22)

One run each, back to back, 45 s from the 9th second after start, a copy of the owner's settings, 3440x1440, 240 Hz, 200%. CPU is percent of one core.

| Setup | Before (4135961) | After |
|---|---|---|
| Rain effect, live glass | 24.5% CPU, 7.7% GPU, 63 MB VRAM, 281 MB private | 11.2% CPU, 1.4% GPU, 51 MB VRAM, 283 MB private |
| Dock effect off | 12.9% CPU, 2.3% GPU, 60 MB VRAM, 277 MB private | 6.6% CPU, 0.2% GPU, 41 MB VRAM, 268 MB private |

Tried and dropped: limiting the flip clock to 60 frames a second (9.4 and 9.6% before, 8.8 and 9.4% after: within the noise).
