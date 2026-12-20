# Security review 1.2.0 (by hand)

| Severity | File | Risk | Result |
|---|---|---|---|
| Medium | Services/StageMode.cs | Moving other apps' windows; a crash could leave them off screen | Recovery file restores them at the next start; elevated windows are never touched; only SetWindowPlacement/SetWindowPos (no injection) |
| Medium | Services/VoiceControl.cs | Microphone | Only after the hotkey; indicator shown; recogniser disposed after one phrase; no audio saved; closed phrase list; offline |
| Low | Services/DockClickActions.cs | Launch from a click | Goes through ShortcutPolicy.Allowed; explorer /select uses ArgumentList; close/hide only post WM_CLOSE / minimise |
| Low | Preferences (TrayRules, Click*, Ramadan*, Voice*) | Hand-edited or restored settings | Every new field is cleaned in Preferences.Parse (enum range, key prefix, size caps, text cleaned) and tested |
| Low | DockLayoutKit targets | Fake targets in settings | Strict regex `^[0-9a-f]{8,32}$`; never passed to Process.Start (TryOpenShortcut and click actions return early) |
| Low | PrayerAzan custom file | Arbitrary file played | local path only, mp3/wav/m4a, 10 KB to 15 MB, copied into the data folder |
| Info | Network (first pass) | None added | No new network calls |
| Medium | Services/ScreenshotKeys.cs | A low-level keyboard hook sees every key | Armed only while live glass is on; reads only the key code (Print Screen, Win+Shift+S), stores nothing, never swallows a key; torn down with the glass; `IsScreenshot` is pure and tested |
| Medium | Services/Lyrics.cs, LocalLyrics.cs | Song title and artist leave the PC; local files are read | New installs ask once and send nothing while lyrics are off; HTTPS to LRCLIB with a timeout and a size cap; local `.lrc` only (depth 4, 6000 files, 512 KB each), no network when found |
| Low | Services/RecentPlay.cs | Opens a web address for a clicked recent song | The address is built from the song name (escaped), `ShortcutPolicy.Allowed` decides, only https to YouTube or Spotify |
| Low | Widgets/CurrencyWidget.cs | Network, a cache file, own rates | frankfurter.app only while the widget is shown (10 s timeout); cache and own rates are parsed leniently (bad parts ignored); own rates stay on this PC |
| Medium | Widgets/VoiceMemoWidget.cs, Services/VoiceRecorder.cs | Microphone | Starts only on a click; red dot and timer show it; Windows' privacy switch is honoured and explained; the folder from settings must be a full local path (no share, no relative path) and is left out of backups |
| Low | Services/StandbyWindow.cs | A full-screen window | Opens only by a click, a menu, a shortcut that is off by default, or the optional auto start (off); closes on any key, click, focus loss, lock, sleep, display change; never above the lock screen or UAC; keep-awake only if switched on and released on close |
| Low | Services/AppBarReservation.cs | Reserves screen edges | Documented SHAppBarMessage inside the Explorer scope; released on close |
| Low | Services/ReleaseUpdate.cs | Background updates for all-users installs | Same signed-hash download path as before; the all-users install still raises Windows' UAC prompt; never installs while a file operation runs |
| Info | Settings from old or imported files | New fields | Cleaned on use (look, color, size, font, quiet times, currency table, display key); tests load `{}` and old samples |

No new NuGet package. Not covered: a Narrator and Windows 10 pass.
