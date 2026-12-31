# Automations

**What it does.** Rules of the kind "when this happens, do that" (Settings > Tools > Automations). High risk: it starts programs by itself.

**Files.** `Services/Automations.cs` (pure: rules, trigger state machine, actions, log), `Services/AutomationHost.cs` (watchers, and the real Windows side), `App.Automations.cs`, `SettingsWindow.Automations.cs`, `Models/Features/AutomationsSettings.cs`.

**Triggers.** Time, app opens, display connected, Wi-Fi name, battery level, USB arrival (drive, phone, sound device), focus session start/end, prayer time. **Actions.** Dock profile, theme, workspace, volume, keep awake, open a shortcut.

**Rules of behaviour.**
- A rule fires on a change, never for what was there when it was first looked at. A time is due for two minutes.
- The clock stops while the PC is locked or the display is off, and a full-screen app holds back what the clock looks at. A time that passes then, or during sleep, is skipped. After waking or unlocking, a network or screen that is not back within a minute counts as gone; only a real wake-up hides USB arrivals.
- Over a full-screen app nothing is started (open, workspace): the log says skipped. One plug-in reaches a USB rule once. A battery rule is ready again 3 points past its limit.
- A fifth run of one rule within five minutes is held back ("loop" in the log) until the rule has been quiet.
- A watcher exists only while a rule that is on uses it. The USB watcher is shared with the pop-ups (`Automations.UsbWanted`).
- Every shortcut passes `ShortcutPolicy.Allowed` when the file loads and again when it runs; the dock's own commands are not offered.
- A restore switches every rule off, except one this PC already has unchanged, a workspace rule only when its workspace starts the same programs (`Automations.SwitchOff`). That also keeps local rules on when the settings sync applies a file through the restore.
- A profile set by a rule stays until the answer of a Smart Dock Profiles rule changes.
- The log is in memory only: time, rule name, result.
