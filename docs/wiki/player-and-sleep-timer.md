# Player picker and sleep timer

**What it does.** In the music card (timer button above the volume) and the open island (stopwatch button): pick which player the island, the music card, desktop widgets, Standby, the color tint and the media keys follow, or Automatic; and set a sleep timer (15, 30, 45, 60 minutes). Nothing is saved.

**Files.** `Services/PlayerChoice.cs` (the choice and the media keys), `Services/SleepTimer.cs` (the timer and its island card), `Services/WindowsPlayers.cs` (the real players and their audio sessions), `Services/SleepVolumes.cs` (the fade and its note), `Widgets/PlayerPanel.cs` (the controls), `MediaSessions.Pick` (the order).

**Invariants.**
- On Automatic there is no hook and nothing is watched; with the timer off there is no timer.
- The hook decides from memory and queues. A release goes where its press went.
- The choice returns to Automatic when that player has no session any more.
- The sleep timer keeps an end time and looks at the clock at least every 5 seconds (a slept PC pauses on waking). It runs with the display off.
- Only the player's own audio session is faded, never the master volume. It is put back after the pause, on cancel, on exit, at session end and when the player closes.

**Traps.**
- Windows lists one session per browser, so two tabs playing cannot be told apart.
- A player whose audio session cannot be found (matched by program name, Store app id or window app id, on the default output device) is paused without fading.
- Windows remembers an app's volume. `Services/SleepVolumes.cs` notes it in `sleep-volume.json` before the first step, so a crash mid-fade is put right at the next start, or when that player next has an audio session.
- A volume changed by hand during the fade is left alone. Following another player during the fade gives the old one its volume back.
- No test may use `WindowsPlayers` to play, pause or set a volume: put `IMediaPlayers` or `ISleepTarget` stand-ins between.
