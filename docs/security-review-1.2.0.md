# Security review 1.2.0 (by hand)

| Severity | File | Risk | Result |
|---|---|---|---|
| Medium (removed) | Services/StageMode.cs | Moving other apps' windows; a crash could leave them off screen | Recovery file restores them at the next start; elevated windows are never touched; only SetWindowPlacement/SetWindowPos (no injection) |
| Medium (removed) | Services/VoiceControl.cs | Microphone | Only after the hotkey; indicator shown; recogniser disposed after one phrase; no audio saved; closed phrase list; offline |
| Low | Services/DockClickActions.cs | Launch from a click | Goes through ShortcutPolicy.Allowed; explorer /select uses ArgumentList; close/hide only post WM_CLOSE / minimise |
| Low | Preferences (TrayRules, Click*, Ramadan*, Voice*) | Hand-edited or restored settings | Every new field is cleaned in Preferences.Parse (enum range, key prefix, size caps, text cleaned) and tested |
| Low | DockLayoutKit targets | Fake targets in settings | Strict regex `^[0-9a-f]{8,32}$`; never passed to Process.Start (TryOpenShortcut and click actions return early) |
| Low | PrayerAzan custom file | Arbitrary file played | local path only, mp3/wav/m4a, 10 KB to 15 MB, copied into the data folder |
| Info | Network (first pass) | None added | No new network calls |
| Medium | Services/ScreenshotKeys.cs | A low-level keyboard hook sees every key | Armed only while live glass is on (which is the default: glass, Full quality, live glass and no battery saver) and the window can be hidden from capture; reads only the key code (Print Screen, Win+Shift+S), stores nothing, never swallows a key; torn down with the glass; `IsScreenshot` is pure and tested |
| Medium | Services/Lyrics.cs, LocalLyrics.cs | Song title and artist leave the PC; local files are read | New installs ask once and send nothing while lyrics are off; HTTPS to LRCLIB with a timeout and a size cap; local `.lrc` only (depth 4, 6000 files, 512 KB each), no network when found |
| Low | Services/RecentPlay.cs | Opens a web address for a clicked recent song | The address is built from the song name (escaped), `ShortcutPolicy.Allowed` decides, only https to YouTube or Spotify |
| Low | Widgets/CurrencyWidget.cs | Network, a cache file, own rates | frankfurter.app only while the widget is shown (10 s timeout); cache and own rates are parsed leniently (bad parts ignored); own rates stay on this PC |
| Medium | Widgets/VoiceMemoWidget.cs, Services/VoiceRecorder.cs | Microphone | Starts only on a click; red dot and timer show it; Windows' privacy switch is honoured and explained; hiding the widget while the microphone starts stops the recording as soon as it is on; the folder from settings must be a full local path (no share in any spelling: `\\host`, `//host`, `\\?\`; no relative path) and is left out of backups and cleared when a backup is restored |
| Low | Services/StandbyWindow.cs | A full-screen window | Opens only by a click, a menu, a shortcut that is off by default, or the optional auto start (off); closes on any key, click, focus loss, lock, sleep, display change; never above the lock screen or UAC; keep-awake only if switched on and released on close |
| Low | Services/AppBarReservation.cs | Reserves screen edges | Documented SHAppBarMessage inside the Explorer scope; released on close |
| Medium | Services/ReleaseUpdate.cs | Background updates for all-users installs | The SHA-256 comes from the same GitHub release as the installer and the installer is not code-signed, so this is an integrity check, not a publisher check: whoever can publish to the release can publish a matching hash. The all-users install raises Windows' UAC prompt; a declined prompt is remembered for that version; never installs while a file operation runs. Authenticode pinning is not implemented (see SECURITY.md), so automatic install is OFF by default (a saved "on" stays on) |
| Medium | Preferences.RecentApps, Services/RecentApps.cs | Program paths from a settings file or backup were shown and launched without the policy | Every path goes through `ShortcutPolicy.Allowed` when it is stored, before the file is probed, and again at launch (`OpenDockApp`, drop on an icon): no script, no network path |
| Medium | Services/SettingsBackup.cs | A shared backup carried personal data and settable network targets | Export scrubs all four files (note, calendar link, recordings folder, to-dos, recent apps, Ramadan dua, tray rules that name a program path, sticky-note text); import clears the recordings folder and the calendar link |
| Low | NotificationFeed, PrayerAzan, VoiceMemoWidget | A path that points to another PC (NTLM leak on probing) | One test, `ShortcutPolicy.IsNetworkPath`, treats `\\`, `//`, `\/` and `\\?\` the same |
| Info | Settings from old or imported files | New fields | Cleaned on use (look, color, size, font, quiet times, currency table, display key); tests load `{}` and old samples |

No new NuGet package. Not covered: a Narrator and Windows 10 pass.
