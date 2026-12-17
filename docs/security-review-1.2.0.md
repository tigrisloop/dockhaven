# Security review 1.2.0 (by hand)

| Severity | File | Risk | Result |
|---|---|---|---|
| Medium | Services/StageMode.cs | Moving other apps' windows; a crash could leave them off screen | Recovery file restores them at the next start; elevated windows are never touched; only SetWindowPlacement/SetWindowPos (no injection) |
| Medium | Services/VoiceControl.cs | Microphone | Only after the hotkey; indicator shown; recogniser disposed after one phrase; no audio saved; closed phrase list; offline |
| Low | Services/DockClickActions.cs | Launch from a click | Goes through ShortcutPolicy.Allowed; explorer /select uses ArgumentList; close/hide only post WM_CLOSE / minimise |
| Low | Preferences (TrayRules, Click*, Ramadan*, Voice*) | Hand-edited or restored settings | Every new field is cleaned in Preferences.Parse (enum range, key prefix, size caps, text cleaned) and tested |
| Low | DockLayoutKit targets | Fake targets in settings | Strict regex `^[0-9a-f]{8,32}$`; never passed to Process.Start (TryOpenShortcut and click actions return early) |
| Low | PrayerAzan custom file | Arbitrary file played | local path only, mp3/wav/m4a, 10 KB to 15 MB, copied into the data folder |
| Info | Network | None added | No new network calls |

No new NuGet package. Not covered: a Narrator and Windows 10 pass.
