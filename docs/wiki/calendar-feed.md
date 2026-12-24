# Calendar feed

**What it does.** Reads one online iCalendar (.ics) feed and lists its events for the clock card (`Widgets/ClockWidget.cs`) and the desktop calendar (`DesktopWidgets/DeskHubs.cs`).

**Files.** `Services/Widgets/CalendarFeedService.cs`; tests in `Tests/CalendarFeedTests.cs` (made-up feeds, a fixed PC zone).

**Invariants.**
- A series is followed on the clock of its own zone (TZID, UTC, or this PC for a time written without one). Each date is converted to this PC's time afterwards.
- All-day events are plain dates and are never converted.
- An UNTIL or EXDATE written without a zone belongs to the event's zone.
- A changed or cancelled date (RECURRENCE-ID) takes the original date's place.
- A skipped hour keeps the offset from before the gap; a doubled hour means the first one (RFC 5545).
- Work per feed stays limited: 20000 periods and 800 shown dates per event.

**Not read.** RANGE=THISANDFUTURE, RDATE, BYWEEKNO, BYYEARDAY, BYHOUR and finer, BYMONTH outside YEARLY, the feed's own VTIMEZONE blocks (a TZID Windows does not know counts as this PC's time). A YEARLY rule with BYDAY counts inside its months, not across the whole year.
