# The top island and its live cards

**What it does.** A black pill at the top centre of the primary screen: clock, what is playing, notifications, battery, and under them up to three live cards and "+N". Off until switched on (Settings, Widgets, "Live activities in the island"; the saved value is `DockSettings.Island`).

**Files.** `IslandWindow.cs` (the pill, the player, the keyboard), `IslandCards.cs` (the cards), `MainWindow.Island.cs` (on, off, keyboard hand-over), `Services/LiveActivities.cs` (the one card service and its first source, the timers), `Services/Countdowns.cs` (countdown end times and alarms), `SettingsWindow.LiveActivities.cs` (the switch).

**Showing a card from another feature.** Call `LiveActivities.Shared.Show(new LiveActivity(id, icon, title, priority) { ... })` and `Remove(id)`, on the UI thread. Both do nothing while the island is off. A feature that needs a watcher adds a source to the list of `LiveActivities.Shared`: it starts when the island comes on and returns what stops it. A feature with a switch of its own starts and stops its watcher with both switches.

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
- A test that turns a board on with `TimerCards.Start`, or builds a widget, must turn it off or dispose it: the timers' events are static.
- `ScreenReader.Press` alone does not make a `Border` visible to Narrator; the island uses real buttons.
