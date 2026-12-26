# Public holidays on the calendar

**What it does.** The dock clock's month card and every size of the desktop calendar mark the public holidays of the country
chosen in Settings > Widgets. Off until a country is chosen.

**Files.** `Services/Widgets/PublicHolidays.cs` (fetch, cache, read), `SettingsWindow.Holidays.cs` (the picker),
`Widgets/ClockWidget.cs`, `DesktopWidgets/DeskHubs.cs` (`CalendarHub`), `DesktopWidgets/Kinds/ProductivityWidgets.cs`.
The setting is `WidgetSettings.HolidayCountry` (two letters, or null).

**Source.** `https://nagerholidays.com/api/v4/Holidays/{country}/{year}`, no key. Only the country code and the year are
sent. Nationwide holidays of type "Public" are kept; regional ones are left out. Names are English.

**Invariants.**
- A year's list is kept in `holidays/<CC>-<year>.json` in the data folder, asked for again in a new calendar year, and shown
  from there offline. A failed fetch keeps the old list and waits an hour; "no list" (204 or 404) waits a day.
- The picker hands a country over only when the choice has rested (700 ms, or the list closes, loses focus or Settings
  closes): a closed list changes at every arrow key.
- The clock's ring needs 3:1 on every look's day tile (a test checks the built-in ones).
- Nothing is asked for while the setting is off or no calendar (or the Settings place) shows.
- A holiday is a `DateOnly`: no time zone touches it.
- An answer larger than 256 KB, or of another shape, is not saved.
- A restore never sets the country (`SettingsBackup.NoChosenPlaces`): it would make the dock ask a server.

**Traps.** Lists can be incomplete (Iraq 2026 has neither Eid). `PublicHolidays.Shared` keeps a year in memory once read, so a
test that writes a cache file needs its own country code.
