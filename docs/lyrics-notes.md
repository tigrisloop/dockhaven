# Lyrics notes (1.2.0 follow-up)

Area owner: lyrics. Branch of this work: `worktree-wf_2f4005c0-7d2-1`, built on `release/1.2.0` (1617a6f).

## Goal

Free, reliable lyrics for any player Windows reports (Spotify, a browser playing YouTube or YouTube Music, a desktop app), through LRCLIB (https://lrclib.net/docs), with no new package and no change outside lyrics.

## What exists today (read before this work)

- `Services/Lyrics.cs`: the facade (`FindAsync`), the LRC parser, the title cleanup (`SearchMetadata`), the match picker (`Choose`), one static `HttpClient`, a small in-memory cache.
- `Services/LocalLyrics.cs`: `.lrc` search in the Music folder. `Services/LyricOffsets.cs`: per-song timing in `lyric-offsets.json`. `Services/RecentPlay.cs`: "play again" for the recent-songs list; `Services/RecentSongs.cs`: that list and its covers on disk (`recent-songs` in the data folder, 30 days after last played, 200 songs, 10 MB; not in SettingsBackup; recorded by the dock music card and the desktop music widget, only while playing).
- Callers of `Lyrics.FindAsync`: the music card (`Widgets/MediaWidget.Lyrics.cs`), the island (`IslandWindow.cs`), Standby (`StandbyWindow.cs`), the desktop lyrics widget (`DesktopWidgets/Kinds/LyricsDeskWidget.cs`).
- Consent: first press of the card's lyrics button asks once (`AskForLyrics`); Settings has a plain switch that does not ask.

## Plan

1. **LRCLIB client** (`Services/LrclibClient.cs`, instance class, injectable `HttpMessageHandler`, clock, delay and jitter). One request at a time (semaphore), a 250 ms gap between requests, `User-Agent: Dockhaven vX.Y.Z (https://github.com/tigrisloop/dockhaven)` from the assembly version, optional `Lrclib-App-Id` from settings (empty by default, never an API key). On 429 or 503 wait `Retry-After` plus up to 30 % jitter (once, and only when the wait is short), otherwise give up without caching; the body of an error or a non-JSON answer is never parsed. 404 = no lyrics. `instrumental: true` = "Instrumental".
2. **Lookup order** in `Lyrics.LookupAsync`: lyrics off = nothing at all; local `.lrc` (Music folder tree and an optional folder from Settings) > disk cache > `GET /api/get` (title, artist, album, duration) > `GET /api/search` (title and artist; the best entry by artist and a duration within 3 s) > once more with the raw title if the cleaned one found nothing, then stop. At most three requests per song.
3. **Words**: `syncedLyrics` first; when `hasWordSync` is true the word times come from the `lyricsfile` (YAML, read by a small reader, no package); else `plainLyrics`.
4. **Title cleanup** (`Services/TrackTitle.cs`, pure, tested with 15+ real-style titles in English and Arabic). `Lyrics.SearchMetadata` calls it.
5. **Disk cache** (`Services/LyricsCache.cs`) in `<data folder>\lyrics-cache`, keyed by cleaned artist + title + duration, 50 MB maximum, oldest out first, "not found" kept 24 h, found kept 30 days after last use (a length within 3 s finds it). Settings > Lyrics has one button that clears the lyrics and the recent songs.
6. **Privacy**: nothing is sent while lyrics are off, also not by a lookup that was already running (`Lyrics.Enabled = false` cancels it). One consent question (`Services/LyricsConsent.cs`) used by the card and by the Settings switch; it fails closed (a missing or broken settings file means lyrics off and not asked). The text names what goes out: title, artist, album and track length.
7. **Findings in this area**: parser overflow (S-04, R-06, F7), consent (S-07, S-08, R01, X3), in-flight check (R11), desktop widget timer (R15), island handler (R-12), offset direction (X4), local `.lrc` artist (X5), recent songs (X6), offset tests (F13).
8. **Seek and pause**: one pure function turns the player's timeline into the lyric time (paused: no extrapolation, playback rate respected) and is used by the card, the island and Standby. The per-song offset stays.

## Decisions

- The per-song offset now means "the lyrics are this many seconds late": `+` and "later" move the lyrics later. This is the opposite sign of the first 1.2.0 build, which has not been released.
- The duration must fit within 3 s for an entry to be picked (when the player gives a length). A YouTube video that is much longer than the album track therefore finds nothing instead of lyrics that drift.
- Local `.lrc` "next to the file": Windows never tells other apps the path of the file that plays, so only a folder search is possible (Music tree plus one optional folder).

## Result

Built and unit tested: 1480 tests pass (the new strings are still missing from `UiText`, see the pending file, so in a Release build the key itself shows until the lead applies `tools/pending-strings/lyrics.json`).

Files: `Services/LrclibClient.cs`, `LyricsEngine.cs`, `LyricsCache.cs`, `TrackTitle.cs`, `LyricsFile.cs`, `LyricClock.cs`, `LyricsConsent.cs`; changed `Lyrics.cs`, `LocalLyrics.cs`, `LyricOffsets.cs`, `RecentPlay.cs`, `MediaWidget.Lyrics.cs`, `MediaWidget.Card.cs`, `LyricsDeskWidget.cs`, `IslandWindow.cs` and `StandbyWindow.cs` (lyric lines only), `SettingsWindow.xaml`, `SettingsWindow.xaml.cs` (one line), `SettingsWindow.Lyrics.cs`. Outside the lyrics files, small edits: `Models/DockSettings.cs` (`LrclibAppId`), `Services/DockSettingsStore.cs` (a file that cannot be read means lyrics off and not asked), `Services/SettingsBackup.cs` (the app id is scrubbed on export; a restore keeps this PC's `ShowLyrics`, `LyricsAsked`, `LrclibAppId`), `MainWindow.xaml.cs` (two lines: lyrics run only when switched on AND asked).

## Behaviour and limits (honest list)

- `LrclibAppId` has no settings box: put it in `feature-settings.json` by hand. It is sent only if it is letters, digits, dot, dash, underscore.
- Duration within 3 s is strict. A YouTube video with an intro longer than 3 s than the album track finds nothing rather than drifting lyrics. The raw-title retry does not relax this.
- Recent songs are best effort. Spotify: only a search opens (`spotify:search:` in the app, checked by `RecentPlay.IsSafeSpotifyAddress`, or the web search); nothing gives a track link. Browser: the kept video id opens directly (read from the list on the card's back, or found by an earlier click); otherwise the first YouTube result, or the results page when offline. Other players: the kept file path while it is still an audio file, else a search of the Music folder by name, else the person is told. Lyrics show only for songs whose lyrics were looked up before; nothing is fetched ahead. With the dock's music tile off, the desktop widget records only while it can be seen: covered by windows it listens to nothing.
- "Next to the file" for `.lrc`: Windows does not tell the path of the playing file, so only the Music folder tree is searched (title in the file name, artist in the file name or the two parent folder names).
- Offsets file from the first 1.2.0 build: the sign is now "later = plus", so values saved before this change run the other way (1.2.0 was not released).
- The Arabic and Turkish texts of the Earlier and Later buttons were swapped against the English; the pending file fixes them.

## Manual test steps for the lead (no player was run in this batch)

1. Fresh data folder, Spotify playing a song with synced lyrics: music card, lyrics button. The question lists title, artist, album and length. Answer "Not now": no lyrics, no request. Settings, Lyrics switch on: the same question appears; "No" puts the switch back off; "Turn on" then Apply: lyrics appear.
2. Chrome with a YouTube "Artist - Song (Official Video)" (channel not the artist): lyrics found; the status line is not "no lyrics". Repeat with YouTube Music, and with an Arabic song.
3. A desktop player (VLC or Media Player) with a local file: lyrics found if LRCLIB has them, else "No lyrics found"; with a `.lrc` of the right name in `Music\<artist>` it is used with no network (watch with a firewall rule or offline).
4. Seek in the player and pause: the highlighted line follows within a moment, stays still while paused. Press the "+" (Later) timing button: the lines come later; "-" earlier; the number shows the same sign.
5. An instrumental track: "Instrumental". Play the same song again: no new request (check `lyrics-cache` in the data folder gets a file; Settings, Clear lyrics and song history empties it).
6. Turn lyrics off while a song is loading: nothing more is sent. Desktop lyrics widget on the desktop with lyrics off: no timer (idle CPU unchanged); switch lyrics on in Settings: it starts listening without a restart.
7. Island with "lyric line in the island": switch the island off and on three times, change tracks: only one lookup per song.
8. Recent songs list: a Spotify song opens Spotify's search; a YouTube song opens its video (the same one after a restart); restart Dockhaven and open the card and the desktop music widget with nothing playing: the songs and covers are there; a local player's song opens the file from Music or shows the "not in your Music folder" message.
9. Restore a backup made on another PC: lyrics on this PC stay as they were.
