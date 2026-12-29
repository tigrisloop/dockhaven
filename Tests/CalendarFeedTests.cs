using System.Globalization;
using Dockhaven.Services.Widgets;

namespace Dockhaven.Tests;

public class CalendarFeedTests
{
    // Every test says which zone this PC is in. Baghdad has no clock changes.
    private const string Baghdad = "Asia/Baghdad";
    private const string Berlin = "Europe/Berlin";

    private static List<string> Starts(string pcZone, string from, string to, params string[] events)
    {
        var feed = new CalendarFeedService(() => TimeZoneInfo.FindSystemTimeZoneById(pcZone));
        feed.Load("BEGIN:VCALENDAR\r\n" + string.Concat(events) + "END:VCALENDAR\r\n");
        return feed.GetOccurrences(Day(from), Day(to))
            .Select(o => o.Start.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture))
            .ToList();
    }

    private static DateTime Day(string day) => DateTime.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Event(params string[] lines) =>
        "BEGIN:VEVENT\r\nUID:a\r\nSUMMARY:Meeting\r\n" + string.Join("\r\n", lines) + "\r\nEND:VEVENT\r\n";

    [Fact]
    public void Weekdays_are_those_of_the_event_zone_not_of_this_pc()
    {
        // Monday 20:00 in New York is Tuesday morning in Baghdad.
        var starts = Starts(Baghdad, "2026-06-01", "2026-06-20", Event(
            "DTSTART;TZID=America/New_York:20260601T200000",
            "RRULE:FREQ=WEEKLY;BYDAY=MO,TH"));
        Assert.Equal(["06-02 03:00", "06-05 03:00", "06-09 03:00", "06-12 03:00", "06-16 03:00", "06-19 03:00"], starts);
    }

    [Fact]
    public void The_event_keeps_its_hour_over_the_spring_clock_change()
    {
        var starts = Starts(Baghdad, "2026-03-22", "2026-04-06", Event(
            "DTSTART;TZID=Europe/Berlin:20260322T090000",
            "RRULE:FREQ=WEEKLY"));
        Assert.Equal(["03-22 11:00", "03-29 10:00", "04-05 10:00"], starts);
    }

    [Fact]
    public void The_event_keeps_its_hour_over_the_autumn_clock_change()
    {
        var starts = Starts(Baghdad, "2026-10-18", "2026-11-02", Event(
            "DTSTART;TZID=Europe/Berlin:20261018T090000",
            "RRULE:FREQ=WEEKLY"));
        Assert.Equal(["10-18 10:00", "10-25 11:00", "11-01 11:00"], starts);
    }

    [Theory]
    // 02:30 does not exist on 29 March: RFC 5545 reads it with the offset from before the gap.
    [InlineData("20260328T023000", "2026-03-28", "2026-03-31", "03-28 04:30", "03-29 04:30", "03-30 03:30")]
    // 02:30 happens twice on 25 October: the first one counts.
    [InlineData("20261024T023000", "2026-10-24", "2026-10-27", "10-24 03:30", "10-25 03:30", "10-26 04:30")]
    public void A_missing_or_doubled_hour_of_the_event_zone_still_shows(string start, string from, string to, params string[] expected)
    {
        var starts = Starts(Baghdad, from, to, Event($"DTSTART;TZID={Berlin}:{start}", "RRULE:FREQ=DAILY;COUNT=3"));
        Assert.Equal(expected, starts);
    }

    [Fact]
    public void A_UTC_event_follows_the_clock_change_of_this_pc()
    {
        var starts = Starts("America/New_York", "2026-03-01", "2026-03-16", Event(
            "DTSTART:20260301T150000Z", "RRULE:FREQ=WEEKLY"));
        Assert.Equal(["03-01 10:00", "03-08 11:00", "03-15 11:00"], starts);
    }

    [Fact]
    public void A_cancelled_date_of_a_series_is_gone()
    {
        var starts = Starts(Baghdad, "2026-06-01", "2026-06-05",
            Event("DTSTART;TZID=Europe/Berlin:20260601T090000", "RRULE:FREQ=DAILY;COUNT=3"),
            Event("RECURRENCE-ID;TZID=Europe/Berlin:20260602T090000", "DTSTART;TZID=Europe/Berlin:20260602T090000",
                "STATUS:CANCELLED"));
        Assert.Equal(["06-01 10:00", "06-03 10:00"], starts);
    }

    // RFC 5545 asks for no DTSTART on a cancelled date: RECURRENCE-ID names it.
    [Fact]
    public void A_cancelled_date_without_a_start_is_gone()
    {
        var starts = Starts(Baghdad, "2026-06-01", "2026-06-05",
            Event("DTSTART;TZID=Europe/Berlin:20260601T090000", "RRULE:FREQ=DAILY;COUNT=3"),
            Event("RECURRENCE-ID;TZID=Europe/Berlin:20260602T090000", "STATUS:CANCELLED"));
        Assert.Equal(["06-01 10:00", "06-03 10:00"], starts);
    }

    [Fact]
    public void A_moved_date_shows_once_at_its_new_time_even_with_a_UTC_recurrence_id()
    {
        var starts = Starts(Baghdad, "2026-06-01", "2026-06-05",
            Event("DTSTART;TZID=Europe/Berlin:20260601T090000", "RRULE:FREQ=DAILY;COUNT=3"),
            Event("RECURRENCE-ID:20260602T070000Z", "DTSTART;TZID=Europe/Berlin:20260604T150000"));
        Assert.Equal(["06-01 10:00", "06-03 10:00", "06-04 16:00"], starts);
    }

    [Fact]
    public void A_cancelled_single_event_does_not_show()
    {
        Assert.Empty(Starts(Baghdad, "2026-06-01", "2026-06-05",
            Event("DTSTART:20260602T090000", "STATUS:CANCELLED")));
    }

    [Theory]
    [InlineData("FREQ=MONTHLY;BYDAY=-1FR")]
    [InlineData("FREQ=MONTHLY;BYDAY=FR;BYSETPOS=-1")]
    public void Last_Friday_of_the_month(string rule)
    {
        var starts = Starts(Baghdad, "2026-01-01", "2026-04-01",
            Event("DTSTART:20260130T090000", "RRULE:" + rule));
        Assert.Equal(["01-30 09:00", "02-27 09:00", "03-27 09:00"], starts);
    }

    [Theory]
    [InlineData("20260130", "FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1", "01-30 00:00", "02-27 00:00", "03-31 00:00")]
    [InlineData("20260102", "FREQ=MONTHLY;BYDAY=FR;BYSETPOS=1,3;COUNT=3", "01-02 00:00", "01-16 00:00", "02-06 00:00")]
    [InlineData("20260131", "FREQ=MONTHLY;BYMONTHDAY=-1", "01-31 00:00", "02-28 00:00", "03-31 00:00")]
    [InlineData("20260105", "FREQ=WEEKLY;BYDAY=MO,WE,FR;BYSETPOS=-1;COUNT=3", "01-09 00:00", "01-16 00:00", "01-23 00:00")]
    [InlineData("20260105", "FREQ=MONTHLY;BYDAY=MO;COUNT=3", "01-05 00:00", "01-12 00:00", "01-19 00:00")]
    [InlineData("20260102", "FREQ=DAILY;BYDAY=MO,TU,WE,TH,FR;COUNT=3", "01-02 00:00", "01-05 00:00", "01-06 00:00")]
    [InlineData("20260329", "FREQ=YEARLY;BYMONTH=3;BYDAY=-1SU", "03-29 00:00")]
    [InlineData("20260115", "FREQ=YEARLY;BYMONTH=1,3", "01-15 00:00", "03-15 00:00")]
    // RFC 5545's own example of why the week start matters.
    [InlineData("20260106", "FREQ=WEEKLY;INTERVAL=2;BYDAY=TU,SU;WKST=SU;COUNT=4", "01-06 00:00", "01-18 00:00", "01-20 00:00", "02-01 00:00")]
    public void Rules_that_pick_days(string start, string rule, params string[] expected)
    {
        var starts = Starts(Baghdad, "2026-01-01", "2026-04-01",
            Event("DTSTART;VALUE=DATE:" + start, "RRULE:" + rule));
        Assert.Equal(expected, starts);
    }

    [Fact]
    public void Excluded_dates_are_gone_whatever_zone_they_are_written_in()
    {
        var starts = Starts(Baghdad, "2026-06-01", "2026-06-10",
            Event("DTSTART;TZID=Europe/Berlin:20260601T090000", "RRULE:FREQ=DAILY;COUNT=4",
                "EXDATE;TZID=Europe/Berlin:20260602T090000", "EXDATE:20260603T070000Z"));
        Assert.Equal(["06-01 10:00", "06-04 10:00"], starts);
    }

    [Fact]
    public void A_UTC_until_keeps_the_last_date()
    {
        var starts = Starts(Baghdad, "2026-06-01", "2026-06-10",
            Event("DTSTART;TZID=America/New_York:20260601T200000", "RRULE:FREQ=DAILY;UNTIL=20260603T000000Z"));
        Assert.Equal(["06-02 03:00", "06-03 03:00"], starts);
    }

    [Theory]
    [InlineData("UNTIL=20260602", "EXDATE:19990101T000000")]
    [InlineData("UNTIL=20260603T000000", "EXDATE:20260603T200000")]
    public void A_date_written_without_a_zone_belongs_to_the_event_zone(string until, string excluded)
    {
        var starts = Starts(Baghdad, "2026-06-01", "2026-06-10",
            Event("DTSTART;TZID=America/New_York:20260601T200000", "RRULE:FREQ=DAILY;" + until, excluded));
        Assert.Equal(["06-02 03:00", "06-03 03:00"], starts);
    }

    [Theory]
    [InlineData("Asia/Baghdad")]
    [InlineData("America/New_York")]
    [InlineData("Pacific/Kiritimati")]
    public void All_day_events_stay_on_their_date_in_every_zone(string pcZone)
    {
        var starts = Starts(pcZone, "2026-06-01", "2026-06-20",
            Event("DTSTART;VALUE=DATE:20260602", "DTEND;VALUE=DATE:20260603", "RRULE:FREQ=WEEKLY;UNTIL=20260616",
                "EXDATE;VALUE=DATE:20260609"));
        Assert.Equal(["06-02 00:00", "06-16 00:00"], starts);
    }

    [Fact]
    public void The_end_is_as_far_from_the_start_as_in_the_feed()
    {
        var feed = new CalendarFeedService(() => TimeZoneInfo.FindSystemTimeZoneById(Baghdad));
        feed.Load("BEGIN:VCALENDAR\r\n" +
            Event("DTSTART;TZID=Europe/Berlin:20260601T090000", "DTEND;TZID=Europe/London:20260601T100000") +
            "END:VCALENDAR\r\n");
        var item = Assert.Single(feed.GetOccurrences(Day("2026-06-01"), Day("2026-06-02")));
        Assert.Equal(TimeSpan.FromHours(2), item.End - item.Start);
    }

    [Theory]
    [InlineData("FREQ=MONTHLY;BYDAY=FR;BYSETPOS=9")]
    [InlineData("FREQ=YEARLY;INTERVAL=2000000000")]
    [InlineData("FREQ=DAILY;INTERVAL=2000000000")]
    public void A_rule_that_can_never_hit_again_ends_quietly(string rule)
    {
        var starts = Starts(Baghdad, "2026-07-01", "2026-08-01",
            Event("DTSTART:20260602T090000", "RRULE:" + rule));
        Assert.Empty(starts);
    }

    [Fact]
    public void A_zone_change_of_this_pc_is_seen_without_a_restart()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(Berlin);
        var feed = new CalendarFeedService(() => zone);
        feed.Load("BEGIN:VCALENDAR\r\n" + Event("DTSTART:20260602T090000Z") + "END:VCALENDAR\r\n");
        int Hour() => Assert.Single(feed.GetOccurrences(Day("2026-06-02"), Day("2026-06-03"))).Start.Hour;

        Assert.Equal(11, Hour());
        zone = TimeZoneInfo.FindSystemTimeZoneById(Baghdad);
        Assert.Equal(12, Hour());
    }

    // Some programs write the exceptions and the end of an all-day series as date-times.
    [Theory]
    [InlineData("RRULE:FREQ=WEEKLY", "EXDATE;TZID=Asia/Baghdad:20260609T000000", "06-02 00:00", "06-16 00:00")]
    [InlineData("RRULE:FREQ=WEEKLY", "EXDATE:20260608T210000Z", "06-02 00:00", "06-16 00:00")]
    [InlineData("RRULE:FREQ=WEEKLY;UNTIL=20260615T210000Z", "EXDATE:19990101", "06-02 00:00", "06-09 00:00", "06-16 00:00")]
    public void An_all_day_series_reads_date_times_as_their_date(string rule, string excluded, params string[] expected)
    {
        var starts = Starts(Baghdad, "2026-06-01", "2026-06-17",
            Event("DTSTART;VALUE=DATE:20260602", rule, excluded));
        Assert.Equal(expected, starts);
    }

    [Theory]
    [InlineData("RECURRENCE-ID;TZID=Asia/Baghdad:20260609T000000")]
    [InlineData("RECURRENCE-ID:20260608T210000Z")]
    public void A_date_time_recurrence_id_replaces_its_all_day_date(string id)
    {
        var starts = Starts(Baghdad, "2026-06-01", "2026-06-17",
            Event("DTSTART;VALUE=DATE:20260602", "RRULE:FREQ=WEEKLY"),
            Event(id, "DTSTART;VALUE=DATE:20260611"));
        Assert.Equal(["06-02 00:00", "06-11 00:00", "06-16 00:00"], starts);
    }

    [Fact]
    public void A_midnight_series_drops_a_date_excluded_as_a_plain_date()
    {
        var starts = Starts(Baghdad, "2026-06-01", "2026-06-17",
            Event("DTSTART:20260602T000000", "RRULE:FREQ=WEEKLY", "EXDATE;VALUE=DATE:20260609"));
        Assert.Equal(["06-02 00:00", "06-16 00:00"], starts);
    }

    // BYDAY and BYMONTHDAY together name the days that are both.
    [Theory]
    [InlineData("20261103", "FREQ=YEARLY;BYMONTH=11;BYDAY=TU;BYMONTHDAY=2,3,4,5,6,7,8", "2026-11-03", "2027-11-02")]
    [InlineData("20260213", "FREQ=MONTHLY;BYDAY=FR;BYMONTHDAY=13;COUNT=3", "2026-02-13", "2026-03-13", "2026-11-13")]
    [InlineData("20260131", "FREQ=MONTHLY;BYDAY=SA,SU;BYMONTHDAY=-1;COUNT=3", "2026-01-31", "2026-02-28", "2026-05-31")]
    public void BYDAY_and_BYMONTHDAY_both_have_to_match(string start, string rule, params string[] expected)
    {
        var feed = new CalendarFeedService(() => TimeZoneInfo.FindSystemTimeZoneById(Baghdad));
        feed.Load("BEGIN:VCALENDAR\r\n" + Event("DTSTART;VALUE=DATE:" + start, "RRULE:" + rule) + "END:VCALENDAR\r\n");
        var days = feed.GetOccurrences(Day("2026-01-01"), Day("2028-01-01"))
            .Select(o => o.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Assert.Equal(expected, days);
    }

    // A feed is untrusted text and is expanded on the UI thread: a long list must not stall it.
    [Theory]
    [InlineData("FREQ=YEARLY;BYMONTH=", "1", 300, ";BYDAY=", "MO", 300)]
    [InlineData("FREQ=DAILY;BYDAY=", "{n}MO", 300_000, "", "", 0)]
    [InlineData("FREQ=MONTHLY;BYMONTHDAY=", "1", 100_000, "", "", 0)]
    [InlineData("FREQ=DAILY;BYSETPOS=", "1", 100_000, "", "", 0)]
    public void Long_lists_in_a_rule_cost_little(string head, string item, int times, string next, string other, int otherTimes)
    {
        static string List(string item, int times) =>
            string.Join(",", Enumerable.Range(1, times).Select(n => item.Replace("{n}", n.ToString(CultureInfo.InvariantCulture))));
        var rule = head + List(item, times) + next + List(other, otherTimes);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        Starts(Baghdad, "2026-06-01", "2026-07-01", Event("DTSTART:16010101T090000", "RRULE:" + rule));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"took {clock.Elapsed}");
    }

    [Theory]
    [InlineData("20260602T090000", "RRULE:FREQ=YEARLY;UNTIL=99991231", "06-02 09:00")]
    [InlineData("20260602T090000", "DTEND:99991231T235959", "06-02 09:00")]
    [InlineData("99991231", "DTEND:99991231")]
    [InlineData("99991231", "SUMMARY:No end")]
    public void Dates_at_the_end_of_the_calendar_do_not_throw(string start, string line, params string[] expected)
    {
        var starts = Starts(Baghdad, "2026-06-01", "2026-06-05", Event("DTSTART:" + start, line));
        Assert.Equal(expected, starts);
    }

    [Fact]
    public void A_long_length_in_a_series_does_not_throw()
    {
        var starts = Starts(Baghdad, "2026-06-01", "2026-06-03",
            Event("DTSTART:20260601T090000", "DTEND:99991231T235959", "RRULE:FREQ=DAILY"));
        Assert.Equal(["06-01 09:00", "06-02 09:00"], starts);
    }

    [Theory]
    [InlineData("FREQ=DAILY;WKST=SU")]
    [InlineData("FREQ=WEEKLY;WKST=SU")]
    [InlineData("FREQ=YEARLY;WKST=SU", "01-01 09:00")]
    public void A_series_from_year_one_does_not_throw(string rule, params string[] expected)
    {
        var starts = Starts(Baghdad, "2026-01-01", "2026-02-01", Event("DTSTART:00010101T090000", "RRULE:" + rule));
        Assert.Equal(expected, starts);
    }
}
