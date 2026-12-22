# Dock extras added in the 1.2.0 batch (2026-12-20)

What it does, where it lives, what to watch for. All of it follows the repo rules: strings through `UiText`, settings through `DockSettings` / `WidgetSettings` (so `SettingsBackup` carries them; the recordings folder is scrubbed), launches through `ShortcutPolicy.Allowed`, and a feature that is off holds no timer, hook or listener.

| Area | Files | Notes |
|---|---|---|
| Appbar helper | `Services/AppBarReservation.cs`, `DockWindow.cs`, `TopBarWindow.cs`, `Services/TaskbarReplacementSession.cs` | One helper reserves a strip on the dock's own monitor edge only (none while auto-hiding); follows size, edge, DPI, display changes, Explorer restart (`TaskbarCreated`) and sleep; released when the window closes. `DOCKHAVEN_CHECK_ONLY=appbars` compares an own maximized window with each compact dock. |
| Lyrics | `Services/Lyrics.cs`, `LocalLyrics.cs`, `LyricOffsets.cs`, `Widgets/MediaWidget.Lyrics.cs`, `IslandWindow.cs` | New installs start with lyrics off and ask once (LRCLIB gets the song title and artist); local `.lrc` first; enhanced-LRC word highlight; per-song offset in `lyric-offsets.json` (not in settings, so a backup never carries song names). |
| Window animations | `Services/WindowEffects.cs`, `GenieAnimator.cs` | 20 open and close styles chosen in Settings, Dock Extras. Each is a pure shape (`WindowEffects.PointAt`): p=0 the window, p=1 inside the tile (Fade and Slide fade out instead); Z only orders folded parts; dock-leaning ones are worked out for a bottom dock and turned (`Frame`/`Unframe`). `GenieAnimator.NewMesh` cuts the picture into pieces for blinds, shutter and shatter, and finer diagonal-aligned cells for origami. |
| Player looks | `Widgets/PlayerLookView.cs` (movement), `Widgets/PlayerLookView.Looks.cs` (drawings), `Services/PlayerLooks.cs` | Ten looks, vector only, each drawn on a sheet 100 high. A builder adds endless movements with `Spin`/`Swing` (24 fps), a playing/paused change with `_pose` + `Glide`, and song progress with `_follow`; all elements are new on every build. Motion stops on pause, hide, lock, energy saver or animations off. Trap for tests: never pump the dispatcher after `TestApplication.Ensure()`, it runs `App.OnStartup`. |
| Dock effects | `Services/DockEffects.More.cs` | 10 more particle effects. |
| Screenshots | `MainWindow.DockGlass.cs` | The dock is never hidden from capture (2026-12-21: the old `WDA_EXCLUDEFROMCAPTURE` made it invisible to screenshots, recordings and remote desktops, and needed a key hook). The live glass samples with a plain screen copy, which skips layered windows such as the dock. |
| Bluetooth | `Services/Widgets/BluetoothBatteries.cs`, `ControlCenter.Bluetooth.cs` | Paired list with connected state and battery, search for nearby devices, pair. |
| Coffee / Tea reminder | `Widgets/ReminderWidget.cs`, `Services/DrinkCounts.cs` | One timer. Counts live in `drink-counts.json` (water and coffee, per day, reset by the date in the file); coffee is quiet from the chosen time until 06:00. |
| Color picker | `Widgets/ColorsWidget.cs`, `Services/ColorTools.cs` | HEX, RGB, HSL, CSS; Alt+Shift+C (off by default); 12 pinned; WCAG contrast. |
| Voice memo | `Widgets/VoiceMemoWidget.cs`, `Services/VoiceRecorder.cs`, `MicLevel.cs` | `Windows.Media.Capture` to .m4a, MCI .wav fallback; a blocked microphone gets its own message. Level meter reads Core Audio's peak only while recording. |
| Currency | `Widgets/CurrencyWidget.cs`, `Services/CurrencyRates.cs` | Any ECB pair, last rates on disk (`currency-rates.json`), your own rate "1 USD = n CODE" marked "your rate". |
| Notifications | `NotificationBanner.cs`, `Services/Notifications/QuietMode.cs`, `MainWindow.Notifications.cs` | Full or one-line banner; quiet mode (hand, schedule, full screen); hide message text (banner and Narrator name); moon in the island. |
| Standby | `StandbyWindow.cs`, `Services/StandbyLogic.cs`, `StandbyHost.cs` | Full-screen face on one display. Closes on key, click, wheel, lost focus, lock, sleep, display change. The auto-start timer exists only while the setting is on. |
| Clock looks | `Widgets/ClockLookView.cs`, `Services/ClockLooks.cs`, `Widgets/ClockWidget.cs` | Seven looks next to Classic; the tree is rebuilt only when an option changes. `DOCKHAVEN_CHECK_ONLY=clocklooks` draws every look and checks it fits. |
| New-UI check | `Checks.NewUi.cs` | `DOCKHAVEN_CHECK_ONLY=newui` opens Standby for 2 s and builds the coffee, colors, memo and currency cards, the notification options, Control Center and the dock menu, so a throw there fails the check, not the dock. |
| Updates | `Services/ReleaseUpdate.cs`, `Preferences.cs` | Automatic update can run for per-user and all-users installs when switched on (Windows' UAC prompt is the consent); it is ON by default (the owner asked for automatic install for all users); the installer is unsigned, so the SHA-256 is an integrity check only. Needs `-p:UpdateRepository=owner/name` at build time. |
| Masking | `Services/MacIconPack.cs` | Programs the pack does not cover get the pack's rounded shape (clip only, no tile). |

## Traps
- `Edge` is internal: unit tests must not put it in a public signature.
- SHAppBarMessage must run inside `TrayHost.ExplorerAppBarScope`.
- The data folder: tests and checks always run with `DOCKHAVEN_DATA`.
