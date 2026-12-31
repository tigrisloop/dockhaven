# The top island and its live cards

**What it does.** A black pill at the top centre of the primary screen: clock, what is playing, notifications, battery, and under them up to three live cards and "+N". Off until switched on (Settings, Widgets, "Live activities in the island"; the saved value is `DockSettings.Island`).

**The "+N".** A button that lists every card, with its buttons, until the panel closes.

**Files.** `IslandWindow.cs` (the pill, the player, the keyboard), `IslandWindow.Activities.cs` (the player's card, the watched sources' switches), `IslandCards.cs` (the cards), `MainWindow.Island.cs` (on, off, keyboard hand-over), `Services/LiveActivities.cs` (the one card service and its first source, the timers), `Services/Countdowns.cs` (countdown end times and alarms), `Services/DownloadWatcher.cs` (downloads), `ClaudeCards` in `Services/ClaudeActivityWatcher.cs`, `TransferCards` in `Files/TransferProgress.cs`, `SettingsWindow.LiveActivities.cs` (the switches).

**The cards.**

| Source | Card | Switch | Priority |
| --- | --- | --- | --- |
| Countdowns, focus, sleep timer | time left and buttons | the island | 50, paused 20 |
| Dockhaven's own transfers (`TransferList`; Explorer's copies cannot be seen) | destination and progress | the island | 40 |
| Downloads | name and size so far, no percentage | its own, off at first | 35 |
| Claude Code sessions at work | project; the step on the second line | its own, off at first | 30 |
| Music | song and artist; while it shows, the pill and the panel do not repeat it | the island | 10 |

**Showing a card from another feature.** Call `LiveActivities.Shared.Show(new LiveActivity(id, icon, title, priority) { ... })` and `Remove(id)`, on the UI thread. Both do nothing while the island is off. A feature that needs a watcher adds a source to the list of `LiveActivities.Shared`: it starts when the island comes on and returns what stops it. A feature with a switch of its own wraps its watcher in `WatchedCards`: it exists only while both switches are on, and pauses while the island is hidden, the session is locked or the display off (its cards stay). Text that changes often goes in `LiveActivity.Detail`, which is shown but never announced.

**Processor graph.** With "Processor graph in the island" on, the pill shows the last minute of processor load, and the open panel the other readings ([system-monitor.md](system-monitor.md)).

**Sound bars.** With "Music visualizer" on, the pill shows small bars while the chosen player plays ([visualizer.md](visualizer.md)).

**Order.** Priority (higher first), then the soonest end, cards without an end last, then the id.

**Invariants.**
- With the island off no source runs and no card is kept.
- The timers do not depend on the island: the focus timer and the countdowns own their alarms.
- A title is what Narrator announces (politely) when it changes, so it must not contain anything that changes every second. The time left comes from `Ends`.
- A title that says a state (paused) also sets `Name`, what it is without the state: that is what is heard with "ended".
- A click never takes the focus. The keyboard comes in from the dock keyboard (Alt+Shift+D, then I); only then are the controls focusable. Esc (or Alt+F4, which must not close the island) goes back to the window used before.
- The island hides under a full-screen app. While it is hidden, or the session is locked or the display off, the cards are not redrawn; the next tick that can be seen catches up.
- While a card has the keyboard focus its screen reader name changes only with its title, or the time left would be read every second.
- A card that cannot be drawn and a source that cannot start are logged by id, without their texts, and the rest goes on. A countdown rings even if a listener of `Countdowns.Changed` throws.
- A countdown card's end is a time of day, so it is worked out again when the PC's clock is changed.
- The dock keys pressed while the keyboard is in the island give back the window that was in front before the island.
- The player is the one `MediaSessions.Choose` picks, as on the music card; it can be picked by hand, and the sleep timer shows as a card ([player-and-sleep-timer.md](player-and-sleep-timer.md)).

**Traps.**
- Card ids are logged when a card cannot be drawn: no file or project name goes into an id.
- Downloads: only `.crdownload`, `.part`, `.partial` and `.opdownload` files that grow. Windows reports a growing size late, so the folder watcher alone is not enough; the few candidates are looked at every two seconds, and not at all when nothing grows for a minute.
- A Claude session counts as at work until it says it is done or has written nothing for 5 minutes (a long command writes nothing).
- A test that turns a board on with `TimerCards.Start`, or builds a widget, must turn it off or dispose it: the timers' events are static.
- `ScreenReader.Press` alone does not make a `Border` visible to Narrator; the island uses real buttons.
