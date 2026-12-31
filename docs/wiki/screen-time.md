# Screen time

**What it does.** Per program, the time it was in front each day, the seven-day total, and an optional daily limit with a message. Off at first.

**Files.** `Services/ScreenTime.cs` (the pure counter, the host, the Windows calls), `Services/ScreenTimeStore.cs` (`screen-time.json`), `ScreenTimeWindow.cs`, `App.ScreenTime.cs`, `SettingsWindow.ScreenTime.cs`.

**Counting.** The foreground event of `WindowEvents` plus one 30 s timer while on; `SessionPause` (lock, display off) stops the timer. Durations come from `Environment.TickCount64`, the day from the clock. A gap over 2 minutes between two looks is a sleep and is dropped. 5 minutes without input stops the count unless `CallNtPowerInformation` says something keeps the screen on.

**Private.** The file holds program names, days, seconds, limits. At most 30 days. Not in `SettingsBackup.Files`; a restore never switches it on. Clear removes the times and the `.bad` copies and keeps the limits. It is separate from `app-usage.json`.

**Limits of it.**
- The display request is for the whole PC: a video behind another window keeps the front program counting. Dockhaven's own "keep the screen on" is ignored; another tool's (PowerToys Awake) is not.
- A game played with a controller only, that does not ask to keep the screen on, stops counting after 5 minutes.
- A program is named by its file description, or else its file name; two programs with one name share a line.
- A full-screen program keeps counting; its reminder waits until quiet mode (which full screen is) ends.
