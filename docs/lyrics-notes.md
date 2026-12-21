# Lyrics notes (1.2.0 follow-up)

Area owner: lyrics. Branch of this work: `worktree-wf_2f4005c0-7d2-1`, built on `release/1.2.0` (1617a6f).

## Goal

Free, reliable lyrics for any player Windows reports (Spotify, a browser playing YouTube or YouTube Music, a desktop app), through LRCLIB (https://lrclib.net/docs), with no new package and no change outside lyrics.

## What exists today (read before this work)

- `Services/Lyrics.cs`: the facade (`FindAsync`), the LRC parser, the title cleanup (`SearchMetadata`), the match picker (`Choose`), one static `HttpClient`, a small in-memory cache.
- `Services/LocalLyrics.cs`: `.lrc` search in the Music folder. `Services/LyricOffsets.cs`: per-song timing in `lyric-offsets.json`. `Services/RecentPlay.cs`: "play again" for the recent-songs list.
- Callers of `Lyrics.FindAsync`: the music card (`Widgets/MediaWidget.Lyrics.cs`), the island (`IslandWindow.cs`), Standby (`StandbyWindow.cs`), the desktop lyrics widget (`DesktopWidgets/Kinds/LyricsDeskWidget.cs`).
- Consent: first press of the card's lyrics button asks once (`AskForLyrics`); Settings has a plain switch that does not ask.

## Plan

1. **LRCLIB client** (`Services/LrclibClient.cs`, instance class, injectable `HttpMessageHandler`, clock, delay and jitter). One request at a time (semaphore), a 250 ms gap between requests, `User-Agent: Dockhaven vX.Y.Z (https://github.com/tigrisloop/dockhaven)` from the assembly version, optional `Lrclib-App-Id` from settings (empty by default, never an API key). On 429 or 503 wait `Retry-After` plus up to 30 % jitter (once, and only when the wait is short), otherwise give up without caching; the body of an error or a non-JSON answer is never parsed. 404 = no lyrics. `instrumental: true` = "Instrumental".
2. **Lookup order** in `Lyrics.LookupAsync`: lyrics off = nothing at all; local `.lrc` (Music folder tree and an optional folder from Settings) > disk cache > `GET /api/get` (title, artist, album, duration) > `GET /api/search` (title and artist; the best entry by artist and a duration within 3 s) > once more with the raw title if the cleaned one found nothing, then stop. At most three requests per song.
3. **Words**: `syncedLyrics` first; when `hasWordSync` is true the word times come from the `lyricsfile` (YAML, read by a small reader, no package); else `plainLyrics`.
4. **Title cleanup** (`Services/TrackTitle.cs`, pure, tested with 15+ real-style titles in English and Arabic). `Lyrics.SearchMetadata` calls it.
5. **Disk cache** (`Services/LyricsCache.cs`) in `<data folder>\lyrics-cache`, keyed by cleaned artist + title + duration, 50 MB maximum, oldest out first, "not found" kept 24 h, found kept 30 days. Settings > Lyrics gets a "Clear lyrics cache" button.
6. **Privacy**: nothing is sent while lyrics are off, also not by a lookup that was already running (`Lyrics.Enabled = false` cancels it). One consent question (`Services/LyricsConsent.cs`) used by the card and by the Settings switch; it fails closed (a missing or broken settings file means lyrics off and not asked). The text names what goes out: title, artist, album and track length.
7. **Findings in this area**: parser overflow (S-04, R-06, F7), consent (S-07, S-08, R01, X3), in-flight check (R11), desktop widget timer (R15), island handler (R-12), offset direction (X4), local `.lrc` artist (X5), recent songs (X6), offset tests (F13).
8. **Seek and pause**: one pure function turns the player's timeline into the lyric time (paused: no extrapolation, playback rate respected) and is used by the card, the island and Standby. The per-song offset stays.

## Decisions

- The per-song offset now means "the lyrics are this many seconds late": `+` and "later" move the lyrics later. This is the opposite sign of the first 1.2.0 build, which has not been released.
- The duration must fit within 3 s for an entry to be picked (when the player gives a length). A YouTube video that is much longer than the album track therefore finds nothing instead of lyrics that drift.
- Local `.lrc` "next to the file": Windows never tells other apps the path of the file that plays, so only a folder search is possible (Music tree plus one optional folder).

## Not verifiable here

No player may be started while this batch runs, so Spotify, Chrome/YouTube and a desktop player were not tried. The manual steps are at the end of this file once the work is done.
