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

## Spotify's own volume (F18, `Services/SpotifyVolume.cs`)

While Spotify is the player, the volume slider of the music card and of the island moves Spotify's in-app volume, through the slider in Spotify's window (UI Automation RangeValue). The card says "Spotify volume"; the island says it in the slider's tip and screen reader name. **Not yet tried against the real Spotify.**

- A level counts only when it reads back (150 ms later, one more look after that). Those waits also space a drag's writes.
- No slider found (tray), no answer in 3 s, or a level that is not taken: the Windows volume takes over, the reason is logged once, and it is tried again the next time the card or the panel opens. The level that was not taken is not applied to the Windows volume.
- The slider is picked only when sure (`SpotifyVolume.Pick`): from 0 to 1 or 100 and named "volume", else the only one from 0 to 1. The progress bar must never be taken.
- Mute sets it to 0 and puts the level back only while it is still 0.
- Spotify is asked only while the card or the island's panel is open and Spotify is the player.

**By hand** (start with the Windows volume low; for the normal and the Store Spotify):

1. Play a song, open the music card: it must say "Spotify volume" and show the level Spotify's own slider shows.
2. Drag the card's slider slowly: Spotify's slider **and the loudness** follow, the song does not jump, the Windows volume stays.
3. Press mute twice: silent, then the old level. Press mute, change the volume in Spotify, press mute again: it mutes, it does not restore.
4. Do 1 and 2 on the island's panel.
5. Minimize Spotify, then close it to the tray: each time either 2 still works or the card says "Computer volume" and the log has one "Spotify volume:" line.
6. If it says "Computer volume" with Spotify in view, the slider was not found: note its name and range with Inspect or Accessibility Insights.
