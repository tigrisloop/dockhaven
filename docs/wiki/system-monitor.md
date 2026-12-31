# System monitor and alerts

**What it does.** One sampler reads the PC's load for the dock's System widget, the desktop system widgets, a small processor graph in the island and alerts. The graph and every alert are off at first (Settings, Widgets, "System monitor and alerts").

**Files.** `Services/SystemMetrics.cs` (sampler, the sums, the Windows calls), `Services/SystemAlerts.cs` (rules and watcher), `IslandWindow.SystemMonitor.cs`, `SettingsWindow.SystemMonitor.cs`, `Models/Features/SystemMonitorSettings.cs`, `Widgets/SystemWidget.cs`, `SystemHub` in `DesktopWidgets/DeskHubs.cs`.

**Readings.** Processor (GetSystemTimes) and memory are always read. Network, graphics load, disk activity and the NVIDIA card are `MetricParts`: read only while a watcher asks. Graphics and disk are performance counters added by their English names, so they work on every Windows language and graphics maker; graphics load is the busiest engine, disk activity the busiest disk. The one temperature is the NVIDIA card's (nvml.dll); no administrator rights or driver, so the processor's is not shown. A value that cannot be read is null and its row is hidden; a counter that started again gives no value.

**Invariants.**
- No watcher, no timer and no source. A locked session or a display that is off stops the timer and closes the source (counters and nvml).
- A watcher may rest (`resting`): the alerts do so under a full-screen app. While all rest the source is closed; the timer stays to see it end.
- Alerts due together are one message. No app is named when most of the processor load is in processes that cannot be read, or, for the temperature, when the counters show more than one graphics chip.
- An NVIDIA card that stops answering is asked again after a minute; one never found is not asked again.
- Alerts: the level held for 1 minute, then again 15 minutes later at the earliest. A gap in the readings (over 10 s) or a missing value starts the minute over. Quiet mode holds an alert back without using it up. The clock is `Environment.TickCount64`, so setting the PC's clock changes nothing.
- Processes are looked at only when an alert fires: the busiest for the processor, the largest by memory, the top user of the graphics chip for graphics and temperature. There is no disk or network alert.

**Traps.**
- Listing the network adapters is slow (about 35 to 40 ms with 55 adapters); never make it part of the basic reading.
- A test that builds a `SystemWidget` must put back `UiText.PropertyChanged`: the widget never leaves it.

**Idle cost** (2026-12-31, a 16-thread laptop with an RTX 3070, processor time of the reading thread per reading, one reading every 2 s; measured in the test host, not in the running dock):

| What is on | Per reading |
| --- | --- |
| Graph and alerts off | no reading, no timer from this feature |
| Processor or memory alert, or the island graph with the island closed | 0.01 ms |
| The dock widget's tile (card) | 0.01 ms |
| Disk counters | 0.07 ms |
| Graphics counters | 1 to 12 ms |
| Everything (popup or island open) | 25 to 40 ms, nearly all the adapters |

Not measured: drawing the graph, the cost of waking a second graphics chip, the battery.
