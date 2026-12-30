# Music visualizer

**What it does.** Off by default (Settings, Widgets). On, six small bars in the island's pill move with the sound of this PC while the
chosen player plays; in silence they are a flat line. It needs the island. Sound becomes bar heights at once: it is never copied out,
kept, logged or sent.

**Files.** `native/src/sound.rs` (WASAPI loopback and the filter bank), `Services/LoopbackLevels.cs` (when it runs, the thread and its
loop, the P/Invoke), `Controls/VisualizerBars.cs`, `IslandWindow.Visualizer.cs`, `SettingsWindow.Visualizer.cs`,
`Models/Features/VisualizerSettings.cs`, `Tests/VisualizerTests.cs`.

**How it works.** Six band-pass filters (80 Hz to 8 kHz) run sample by sample while a packet is read, so there is no sample buffer and no
FFT. Each reading turns the energy per band into 0..1 (about 48 dB) and lets a bar fall at most 0.12, so it sinks to the flat line when
packets stop (loopback sends none in silence).

**Invariants.**
- The capture itself ends, not only the drawing: switch off, island hidden, under a full-screen app or under Standby, player not playing, session locked,
  display off or dimmed, Windows animations off, Dockhaven's animation switch off, battery saver. Standby, dimming, the animation settings and the
  battery saver are noticed by the island's one-second tick.
- The thread exists only while it listens. Open, read and close happen on it.
- At most 15 readings and drawings a second (`AnimationPolicy.LoopFrameRate`); unchanged levels are not drawn.
- A lost device, or a new default device (asked about once a second), is closed and opened again after 2 s.
- The Rust code must not panic: a panic ends the whole program (`panic = "abort"`).

**Traps.**
- Loopback hears everything the PC plays, not only the chosen player.
- The island's shadow is a `SurfaceShadow`: as an effect of the pill it was blurred again for every frame of the bars.
- Tests never start a capture: `IslandWindow.SoundSource` takes a made-up source, and the maths has its own exports (`dh_bands_*`).
