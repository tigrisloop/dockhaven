# A feature's place in Settings

**What it does.** Since 1.2.1 every new feature has one place in Settings, one settings record and one search entry, and none of them needs an edit in a shared file.

**Files.** `Services/FeaturePages.cs` (the list: id, tab, search words), `SettingsWindow.Features.cs` (builds the places, `SelectFeature`), `Models/Features/<Id>Settings.cs` (the record), `SettingsWindow.<Id>.cs` (the feature's own controls).

**How to fill a place.**
- Write `private void Build<Id>Panel(StackPanel panel)` in `SettingsWindow.<Id>.cs` and add controls to `panel`. The heading (`SetPage_<Id>`) is already there. Until the method exists, the place, an otherwise empty tab and the Quick Search entry stay hidden.
- It runs when its tab is first opened, and again after a language change. A handler added to something that outlives the window must be removed on `Closed`, and only once.
- Always add something. When the feature cannot work on this PC, add one line that says why: Quick Search offers the place as soon as the method exists.
- Read with `_preferences.Current.<Id> ?? new()`. Save with `SaveFeature(s => s with { <Id> = ((s.<Id> ?? new()) with { ... }).Clean() })`: it starts from what is saved at that moment, so nothing changed elsewhere is lost. Never keep a list from build time and save that.
- Settings can change elsewhere while the window is open (a menu, a shortcut, an automation). Call `OnFeatureRefresh(() => ...)` once and set your controls from `_preferences.Current` there. `SaveFeature` does nothing while that runs. Do not rebuild the place, or the keyboard focus is lost.
- `Clean()` puts every value from a file back into its range. The store already calls it. A missing record means off.
- Give each control an `AutomationProperties.Name`.
- Open a place from elsewhere with `((App)Application.Current).ShowSettings("<Id>")`.

**Traps.** Records are compared by value to find unapplied edits. A list inside a record is compared by reference, so reuse the same list when nothing changed. A setting with private data must also go into the lists in `Services/SettingsBackup.cs`.

**Temperature unit (`Units`).** It has no record of its own: the value is `WidgetSettings.TemperatureUnit` ("auto", "c", "f"), beside the weather city, and goes into the backup with the widgets. Weather reports stay in °C; every temperature is written through `Services/RegionUnits.cs`, which also answers whether the Windows region is metric.
