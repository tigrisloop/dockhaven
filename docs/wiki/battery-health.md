# Battery health

**What it does.** The battery widget's card has a "Battery health" button: wear level, charge cycles, capacity month by month and the laptop maker's own charge limit. Dockhaven changes no setting.

**Files.** `Services/BatteryReport.cs` (run, parse, maker), `Widgets/BatteryHealthView.cs` (the view), `Widgets/BatteryWidget.cs` (button, loading, back), `Tests/BatteryReportTests.cs`.

**Invariants.**
- `powercfg /batteryreport /output <temporary file> /xml` runs only when the view is opened: hidden, through `ShortcutPolicy.Allowed`, stopped after 30 seconds.
- The report holds the computer name and serial numbers. It is deleted right after reading; one left behind by a dock that ended mid-run is deleted at the next opening. Neither is kept in memory beyond the parse.
- The format is not documented. Fields are read as attribute or child element, by name without namespace; anything missing says "not reported". Zero counts as missing.
- No battery, no tile: desktops never see the view.

**Maker tips.** Chosen by the first word of `SystemManufacturer`: Lenovo, ASUS, Dell (and Alienware), HP, Microsoft Surface, otherwise a general line. The app and setting names were checked on the makers' sites on 2026-12-25; Dell Optimizer's wording was not seen again in the second check.

**Traps.** `powercfg` can refuse with "You do not have the permissions required" for a normal user on some PCs; the view then says Windows gave no report. `XDocument.Parse` allows a DTD, so the parser uses an `XmlReader` that does not. Tests use made-up reports only; never commit a real one.
