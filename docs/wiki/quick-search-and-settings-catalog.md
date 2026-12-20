# Quick Search and the settings catalog

**What it does.** One list of Windows Settings pages, Control Panel items and Windows tools (`Services/SettingsCatalog.cs`) feeds both Quick Search (`Overlays.cs`, through `Services/QuickSearchActions.cs`) and the Start menu search (`StartMenuWindow.xaml.cs`).

**Files.** `Services/SettingsCatalog.cs` (the list, filtering and matching), `Services/QuickSearchActions.cs` (thin wrapper for Quick Search), `StartMenuWindow.xaml.cs` (`_settings`, `SearchForm`, `Rank`), `Services/ShortcutPolicy.cs` (a catalog target is always allowed, so it can be pinned).

**Invariants.**
- Names are UiText keys `SetItem_<id>` (English in code, every language in `Assets/Lang`). A new item needs its key in `UiText.cs`, `tools/en_keys.json`, hand-written Turkish and Arabic in `tr.json` and `ar.json`, and a `translate.py --missing` run for the others.
- A target is either `ms-settings:...` or a file name that is resolved inside the Windows system folder. Nothing from user input is ever run.
- `Available()` drops pages that need a newer Windows build (`MinBuild`: 22000 = Windows 11) and tools whose file is missing (for example `gpedit.msc` on Home editions).
- Queries shorter than 2 characters or with no letter or digit find nothing.

**Traps.**
- The shell's "All Control Panel Items" folder returned 0 items through `Shell.Application` in the 1.1.8 test session, so the Control Panel list is curated. Do not switch to reading it without testing on a normal desktop session.
- An alias that equals a common word (for example "mouse") beats names that merely start with it. Keep generic words on the Windows Settings page, not on the classic Control Panel twin.
- "Environment variables" opens System Properties on the Advanced tab; Windows has no direct link that a plain shell open can use.

**Open questions.** Control Panel items that have only a shell GUID (Credential Manager, Devices and Printers) are not in the list yet.
