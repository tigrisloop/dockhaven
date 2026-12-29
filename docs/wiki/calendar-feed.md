# Calendar feed

**What it does.** Reads one online iCalendar (.ics) feed and lists its events for the clock card (`Widgets/ClockWidget.cs`) and the desktop calendar (`DesktopWidgets/DeskHubs.cs`).

**Files.** `Services/Widgets/CalendarFeedService.cs`; tests in `Tests/CalendarFeedTests.cs` (made-up feeds, a fixed PC zone).

**Invariants.**
- A series is followed on the clock of its own zone (TZID, UTC, or this PC for a time written without one). Each date is converted to this PC's time afterwards.
- All-day events are plain dates and are never converted. A date-time EXDATE, UNTIL or RECURRENCE-ID of an all-day series is read as its date (a UTC one as the date it has on this PC).
- An UNTIL or EXDATE written without a zone belongs to the event's zone.
- A changed or cancelled date (RECURRENCE-ID) takes the original date's place. A cancelled one needs no DTSTART.
- Only the answer for the address asked last counts; when the address changes the old events go at once.
- The answer is limited to 16 MiB and 20 seconds. Plain http is allowed: the person types the address.
- A skipped hour keeps the offset from before the gap; a doubled hour means the first one (RFC 5545).
- BYDAY together with BYMONTHDAY names the days that are both.
- This PC's zone is asked for at each use, so a zone change is seen without a restart.
- The feed is untrusted: 20000 periods and 800 shown dates per event, repeated list values are dropped, a month is scanned once whatever the list length, and dates at either end of the calendar must not throw.

**Not read.** RANGE=THISANDFUTURE, RDATE, BYWEEKNO, BYYEARDAY, BYHOUR and finer, BYMONTH outside YEARLY, BYMONTHDAY in daily rules, the feed's own VTIMEZONE blocks (a TZID Windows does not know counts as this PC's time). A YEARLY rule with BYDAY counts inside its months, not across the whole year.
