# A feature's place in Settings

**What it does.** Since 1.2.1 every new feature has one place in Settings, one settings record and one search entry, and none of them needs an edit in a shared file.

**Files.** `Services/FeaturePages.cs` (the list: id, tab, search words), `SettingsWindow.Features.cs` (builds the places, `SelectFeature`), `Models/Features/<Id>Settings.cs` (the record), `SettingsWindow.<Id>.cs` (the feature's own controls).

**How to fill a place.**
- Write `private void Build<Id>Panel(StackPanel panel)` in `SettingsWindow.<Id>.cs` and add controls to `panel`. The heading (`SetPage_<Id>`) is already there. Until the method exists, the place, an otherwise empty tab and the Quick Search entry stay hidden.
- It runs when the window opens and again when the language changes. A handler added to something that outlives the window must be removed on `Closed`, and only once.
- Read with `_preferences.Current.<Id> ?? new()`. Save at once with `_preferences.Save(_preferences.Current with { <Id> = value.Clean() })`: Apply keeps what is saved elsewhere.
- `Clean()` puts every value from a file back into its range. The store already calls it. A missing record means off.
- Give each control an `AutomationProperties.Name`.
- Open a place from elsewhere with `((App)Application.Current).ShowSettings("<Id>")`.

**Traps.** Records are compared by value to find unapplied edits. A list inside a record is compared by reference, so reuse the same list when nothing changed. A setting with private data must also go into the lists in `Services/SettingsBackup.cs`.
