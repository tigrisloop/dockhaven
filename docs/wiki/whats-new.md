# What's new and tour

**What it does.** After an update a What's new page shows a few highlights, each with a button to its place in Settings. A new user gets a four-step tour instead. Each comes by itself once, closes with Esc or one click, and can be opened again from About and from Settings, General.

**Files.** `Services/WhatsNew.cs` (who sees what), `App.WhatsNew.cs` (waiting and opening), `WhatsNewWindow.cs` (also the shared frame), `TourWindow.cs`, `SettingsWindow.WhatsNew.cs`, `Tests/WhatsNewTests.cs`.

**Rules.**
- The state is `seen-version.txt` in the data folder: the version last shown, or `tour` while a new user has not been shown the tour. It is not a setting, so backup, sync, restore and reset leave it alone.
- `WhatsNew.Check` runs before anything saves settings: no settings file means a new user. A state that cannot be read or written shows nothing.
- The window waits 40 seconds (past the Ramadan question), then every 30 seconds while the PC is locked, a full-screen app is in front or a question is open. No timer when nothing is due.
- Showing is what counts: the state is stored just before the window opens, so ending Dockhaven with it open does not bring it back.
- A window whose state cannot be stored does not open by itself. About and Settings still open it.
- Opening one from About or Settings does not use up the other, if that one is still due.

**Each release.** Rewrite the `WhatsNew_*` highlight texts from CHANGELOG.md (at most six), and set `WhatsNew.Highlights` to that version. Without new highlights, leave both: nobody is shown the old page again. The texts are keys, so use new key names rather than rewording.

**Traps.** A script that starts Dockhaven on a prepared profile writes `seen-version.txt` with `999.0`, or the window opens while it runs (`tools/perf-probe.ps1`).

**Not checked on a real PC.** A real Velopack update, a start at sign-in, a full-screen app, and Narrator.
