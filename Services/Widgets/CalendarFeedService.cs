using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

namespace Dockhaven.Services.Widgets;

public sealed record CalendarOccurrence(string Title, string? Location, DateTime Start, DateTime End, bool AllDay);

/// <summary>
/// Reads an iCalendar (.ics) feed, such as Google Calendar's "secret address in iCal format",
/// and expands the common recurrence rules into concrete occurrences.
/// </summary>
public sealed class CalendarFeedService
{
    private const int MaxOccurrencesPerEvent = 800;
    private const int MaxBytes = 16 * 1024 * 1024;   // years of a busy calendar stay far below this
    private List<IcsEvent> _events = [];
    private readonly object _gate = new();
    private string _address = "";   // the one asked for last: only its answer counts

    // Asked for at each use: the PC's zone can change while the dock runs.
    private readonly Func<TimeZoneInfo> _zone;
    private TimeZoneInfo Local => _zone();

    public CalendarFeedService() : this(() => TimeZoneInfo.Local) { }

    private readonly HttpClient _client = WidgetHttp.Client;

    internal CalendarFeedService(Func<TimeZoneInfo> zone) => _zone = zone;

    internal CalendarFeedService(Func<TimeZoneInfo> zone, HttpClient client) : this(zone) => _client = client;

    internal void Load(string text)
    {
        _events = Parse(text);
        HasFeed = true;
    }

    public bool HasFeed { get; private set; }
    public DateTime? LastUpdated { get; private set; }
    public string? LastError { get; private set; }

    public async Task RefreshAsync(string? feedUrl, CancellationToken token)
    {
        var address = feedUrl?.Trim() ?? "";
        lock (_gate)
        {
            // Another address: what the old one gave goes at once, whether or not the new one answers.
            if (address != _address) (_address, _events, LastUpdated, LastError) = (address, [], null, null);
            HasFeed = address.Length > 0;
        }
        if (address.Length == 0) return;

        try
        {
            var url = address.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase) ? "https://" + address[9..] : address;
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.Clear();
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/calendar"));
            // The client's own timeout ends with the headers, so the body has a limit of time and of size here.
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(MaxBytes, limit.Token).ConfigureAwait(false);
            var events = Parse(await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false));
            lock (_gate)
                if (address == _address) (_events, LastUpdated, LastError) = (events, DateTime.Now, null);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or FormatException or UriFormatException
            or InvalidOperationException or ArgumentException or OverflowException) // a malformed line anywhere in the feed
        {
            lock (_gate)
                if (address == _address) LastError = UiText.Get("CalendarFeedError");
        }
    }

    public IReadOnlyList<CalendarOccurrence> GetOccurrences(DateTime from, DateTime to)
    {
        var result = new List<CalendarOccurrence>();
        // A changed or cancelled date of a series takes the original date's place.
        var overrides = _events.Where(e => e.RecurrenceId is not null)
            .SelectMany(e => new[] { (e.Uid, false, Instant(e.RecurrenceId!.Value)), (e.Uid, true, PlainDate(e.RecurrenceId!.Value)) })
            .ToHashSet();

        foreach (var item in _events)
        {
            if (item.Cancelled) continue;
            var length = Length(item);
            foreach (var start in Expand(item, length, from, to))
            {
                if (item.RecurrenceId is null && item.Rule is not null && overrides.Contains((item.Uid, item.Start.AllDay, start))) continue;
                var shown = ToPc(start, item.Start.AllDay);
                var end = ToPc(Later(start, length), item.Start.AllDay);
                if (end <= from || shown >= to) continue;
                result.Add(new CalendarOccurrence(item.Summary, item.Location, shown, end, item.Start.AllDay));
            }
        }

        result.Sort((a, b) => a.AllDay != b.AllDay ? (a.AllDay ? -1 : 1) : a.Start.CompareTo(b.Start));
        return result;
    }

    // An "instant" is UTC for a timed event and the plain date for an all-day one.
    private DateTime Instant(Stamp stamp) => stamp.AllDay ? stamp.Wall : ToUtc(stamp.Wall, stamp.Zone ?? Local);

    // The date an all-day series means by a stamp; some programs write one as a date-time.
    private DateTime PlainDate(Stamp stamp) =>
        stamp.Zone == TimeZoneInfo.Utc ? ToPc(ToUtc(stamp.Wall, stamp.Zone), false).Date : stamp.Wall.Date;

    private DateTime ToPc(DateTime instant, bool allDay) => allDay ? instant : TimeZoneInfo.ConvertTimeFromUtc(instant, Local);

    // A feed may name a date at the very end of the calendar.
    private static DateTime Later(DateTime date, TimeSpan length) =>
        length < DateTime.MaxValue - date ? date + length : DateTime.SpecifyKind(DateTime.MaxValue, date.Kind);

    private static DateTime ToUtc(DateTime wall, TimeZoneInfo zone)
    {
        // RFC 5545: a doubled hour means the first one; a skipped hour keeps the offset from before the gap.
        var offset = zone.IsAmbiguousTime(wall) ? zone.GetAmbiguousTimeOffsets(wall).Max()
            : zone.GetUtcOffset(zone.IsInvalidTime(wall) ? wall.AddDays(-1) : wall);
        return new DateTime(Math.Clamp(wall.Ticks - offset.Ticks, 0, DateTime.MaxValue.Ticks), DateTimeKind.Utc);
    }

    private TimeSpan Length(IcsEvent item)
    {
        var length = item.Duration
            ?? (item.End is { } end ? Instant(end) - Instant(item.Start)
                : item.Start.AllDay ? TimeSpan.FromDays(1) : TimeSpan.Zero);
        return length < TimeSpan.Zero ? TimeSpan.Zero : length;
    }

    /// <summary>The instants of an event. The rule is followed on the clock of the event's own zone.</summary>
    private IEnumerable<DateTime> Expand(IcsEvent item, TimeSpan length, DateTime from, DateTime to)
    {
        var allDay = item.Start.AllDay;
        if (item.Rule is not { } rule)
        {
            yield return Instant(item.Start);
            yield break;
        }

        var zone = item.Start.Zone ?? Local;
        // A date written without a zone is on the event's clock.
        DateTime OfSeries(Stamp stamp) => allDay ? PlainDate(stamp) : ToUtc(stamp.Wall, stamp.Zone ?? zone);
        var excluded = item.Exclusions.Select(OfSeries).ToHashSet();
        DateTime? until = rule.Until is { } last ? OfSeries(last) : null;
        // Two days of margin cover any difference between the event's zone and this PC's.
        var windowEnd = to < DateTime.MaxValue.AddDays(-2) ? to.AddDays(2) : to;
        var produced = 0;
        var yielded = 0;

        foreach (var wall in Candidates(item.Start.Wall, rule, windowEnd))
        {
            if (wall < item.Start.Wall) continue;
            if (wall > windowEnd) yield break;
            var instant = allDay ? wall : ToUtc(wall, zone);
            if (instant > until) yield break;
            if (rule.Count is { } count && produced >= count) yield break;
            produced++;
            if (excluded.Contains(instant)) continue;
            if (ToPc(Later(instant, length), allDay) <= from) continue;
            if (++yielded > MaxOccurrencesPerEvent) yield break;
            yield return instant;
        }
    }

    private static IEnumerable<DateTime> Candidates(DateTime anchor, RecurrenceRule rule, DateTime windowEnd)
    {
        var interval = Math.Clamp(rule.Interval, 1, 100_000);
        var time = anchor.TimeOfDay;
        // Counted in days from year 1: the first week can begin before the calendar does.
        var firstWeek = anchor.Date.Ticks / TimeSpan.TicksPerDay - ((int)anchor.DayOfWeek - (int)rule.WeekStart + 7) % 7;
        var weekdays = rule.ByDay.Select(d => d.Day).Distinct().ToArray();
        var month = new DateTime(anchor.Year, anchor.Month, 1);

        for (var period = 0; period < 20000; period++)
        {
            var step = period * interval;
            List<DateTime> days;
            switch (rule.Frequency)
            {
                case "DAILY":
                {
                    var day = anchor.Date.AddDays(step);
                    if (day > windowEnd) yield break;
                    days = weekdays.Length == 0 || weekdays.Contains(day.DayOfWeek) ? [day] : [];
                    break;
                }
                case "WEEKLY":
                {
                    var week = firstWeek + step * 7L;
                    if (week * TimeSpan.TicksPerDay > windowEnd.Ticks) yield break;
                    days = (weekdays.Length > 0 ? weekdays : [anchor.DayOfWeek])
                        .Select(d => week + ((int)d - (int)rule.WeekStart + 7) % 7)
                        .Where(n => n >= 0).Select(n => new DateTime(n * TimeSpan.TicksPerDay)).ToList();
                    break;
                }
                case "MONTHLY":
                {
                    if (step > (windowEnd.Year - month.Year) * 12 + windowEnd.Month - month.Month) yield break;
                    days = MonthDays(month.AddMonths(step), rule, anchor.Day);
                    break;
                }
                default: // YEARLY
                {
                    var year = anchor.Year + step;
                    if (year > windowEnd.Year) yield break;
                    var months = rule.ByMonth.Count > 0 ? rule.ByMonth : [anchor.Month];
                    days = months.SelectMany(m => MonthDays(new DateTime(year, m, 1), rule, anchor.Day)).ToList();
                    break;
                }
            }

            days = days.Distinct().Order().ToList();
            if (rule.BySetPos.Count > 0)
                days = rule.BySetPos.Select(p => p > 0 ? p - 1 : days.Count + p)
                    .Where(i => i >= 0 && i < days.Count).Distinct().Select(i => days[i]).Order().ToList();
            foreach (var day in days)
                yield return day + time;
        }
    }

    /// <summary>The days of one month a MONTHLY or YEARLY rule names.</summary>
    private static List<DateTime> MonthDays(DateTime month, RecurrenceRule rule, int anchorDay)
    {
        var count = DateTime.DaysInMonth(month.Year, month.Month);
        // BYDAY and BYMONTHDAY must both match. With neither, it is the day of the first date.
        var numbers = rule.ByMonthDay.Count > 0 ? rule.ByMonthDay : rule.ByDay.Count == 0 ? [anchorDay] : null;
        var numbered = numbers?.Select(d => d < 0 ? count + d + 1 : d).ToHashSet();

        // One look at each day, however long the lists are.
        var result = new List<DateTime>();
        for (var day = 1; day <= count; day++)
        {
            if (numbered?.Contains(day) == false) continue;
            var date = month.AddDays(day - 1);
            var weekday = date.DayOfWeek;
            if (rule.ByDay.Count == 0 || rule.ByDay.Contains((0, weekday))
                || rule.ByDay.Contains(((day - 1) / 7 + 1, weekday)) || rule.ByDay.Contains((-((count - day) / 7 + 1), weekday)))
                result.Add(date);
        }
        return result;
    }

    // ---- Parsing -------------------------------------------------------------------------

    /// <summary>A date as written: the clock time and the zone it belongs to (null: this PC's).</summary>
    private readonly record struct Stamp(DateTime Wall, TimeZoneInfo? Zone, bool AllDay);

    private sealed record RecurrenceRule(string Frequency, int Interval, int? Count, Stamp? Until,
        IReadOnlySet<(int Ordinal, DayOfWeek Day)> ByDay, IReadOnlyList<int> ByMonthDay, IReadOnlyList<int> ByMonth,
        IReadOnlyList<int> BySetPos, DayOfWeek WeekStart);

    private sealed class IcsEvent
    {
        public string Uid = "";
        public string Summary = "";
        public string? Location;
        public Stamp Start;
        public Stamp? End;
        public TimeSpan? Duration;
        public bool Cancelled;
        public RecurrenceRule? Rule;
        public Stamp? RecurrenceId;
        public List<Stamp> Exclusions = [];
    }

    private static List<IcsEvent> Parse(string text)
    {
        if (!text.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("iCalendar verisi değil.");

        var lines = Unfold(text);
        var events = new List<IcsEvent>();
        IcsEvent? current = null;
        var depth = 0;

        foreach (var line in lines)
        {
            if (line.Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                current = new IcsEvent();
                depth = 0;
                continue;
            }

            if (current is null) continue;
            if (line.StartsWith("BEGIN:", StringComparison.OrdinalIgnoreCase)) { depth++; continue; }
            if (line.StartsWith("END:", StringComparison.OrdinalIgnoreCase) && depth > 0) { depth--; continue; }
            if (depth > 0) continue; // VALARM and other nested components

            if (line.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                // A cancelled date of a series is kept: it removes that date, and only its RECURRENCE-ID has to name it.
                if (current.Cancelled ? current.RecurrenceId is not null : current.Start.Wall != default)
                    events.Add(current);
                current = null;
                continue;
            }

            var colon = FindValueSeparator(line);
            if (colon < 0) continue;
            var head = line[..colon];
            var value = line[(colon + 1)..];
            var parts = head.Split(';');
            var name = parts[0].ToUpperInvariant();
            var parameters = parts.Skip(1)
                .Select(p => p.Split('=', 2))
                .Where(p => p.Length == 2)
                .ToDictionary(p => p[0].ToUpperInvariant(), p => p[1].Trim('"'), StringComparer.OrdinalIgnoreCase);

            switch (name)
            {
                case "UID": current.Uid = value; break;
                case "SUMMARY": current.Summary = UnescapeText(value); break;
                case "LOCATION": current.Location = string.IsNullOrWhiteSpace(value) ? null : UnescapeText(value); break;
                case "STATUS": current.Cancelled = value.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase); break;
                case "DTSTART": current.Start = ParseDate(value, parameters); break;
                case "DTEND": current.End = ParseDate(value, parameters); break;
                case "DURATION": current.Duration = ParseDuration(value); break;
                case "RRULE": current.Rule = ParseRule(value); break;
                case "RECURRENCE-ID": current.RecurrenceId = ParseDate(value, parameters); break;
                case "EXDATE":
                    foreach (var item in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                        current.Exclusions.Add(ParseDate(item, parameters));
                    break;
            }
        }

        foreach (var item in events.Where(e => string.IsNullOrEmpty(e.Summary)))
            item.Summary = UiText.Get("CalendarUntitled");
        return events;
    }

    private static int FindValueSeparator(string line)
    {
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == ':' && !quoted) return i;
        }
        return -1;
    }

    private static List<string> Unfold(string text)
    {
        var result = new List<string>();
        var builder = new StringBuilder();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t'))
            {
                builder.Append(raw, 1, raw.Length - 1);
                continue;
            }
            if (builder.Length > 0) result.Add(builder.ToString());
            builder.Clear().Append(raw.TrimEnd('\r'));
        }
        if (builder.Length > 0) result.Add(builder.ToString());
        return result;
    }

    private static string UnescapeText(string value) => value
        .Replace("\\n", " ", StringComparison.OrdinalIgnoreCase)
        .Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\").Trim();

    private static Stamp ParseDate(string value, IReadOnlyDictionary<string, string> parameters)
    {
        value = value.Trim();
        if (value.Length == 8 || (parameters.TryGetValue("VALUE", out var kind) && kind.Equals("DATE", StringComparison.OrdinalIgnoreCase)))
            return new Stamp(DateTime.ParseExact(value[..8], "yyyyMMdd", CultureInfo.InvariantCulture), null, true);

        var parsed = DateTime.ParseExact(value.TrimEnd('Z'), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
        var zone = value.EndsWith('Z') ? TimeZoneInfo.Utc
            : parameters.TryGetValue("TZID", out var zoneId) ? FindZone(zoneId) : null;
        return new Stamp(parsed, zone, false);
    }

    private static readonly Dictionary<string, TimeZoneInfo?> ZoneCache = new(StringComparer.OrdinalIgnoreCase);

    private static TimeZoneInfo? FindZone(string id)
    {
        lock (ZoneCache)
        {
            if (ZoneCache.TryGetValue(id, out var cached)) return cached;
            TimeZoneInfo? zone = null;
            try { zone = TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { }
            ZoneCache[id] = zone;
            return zone;
        }
    }

    private static TimeSpan ParseDuration(string value)
    {
        // RFC 5545 duration: [+-]P[nW][nD][T[nH][nM][nS]]
        var negative = value.StartsWith('-');
        var text = value.TrimStart('+', '-');
        if (!text.StartsWith('P')) return TimeSpan.Zero;
        var total = TimeSpan.Zero;
        var number = 0;
        foreach (var c in text[1..])
        {
            if (char.IsDigit(c)) { number = number * 10 + (c - '0'); continue; }
            total += c switch
            {
                'W' => TimeSpan.FromDays(7 * number),
                'D' => TimeSpan.FromDays(number),
                'H' => TimeSpan.FromHours(number),
                'M' => TimeSpan.FromMinutes(number),
                'S' => TimeSpan.FromSeconds(number),
                _ => TimeSpan.Zero
            };
            number = 0;
        }
        return negative ? -total : total;
    }

    private static RecurrenceRule? ParseRule(string value)
    {
        var parts = value.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2)
            .ToDictionary(p => p[0].ToUpperInvariant(), p => p[1], StringComparer.OrdinalIgnoreCase);
        if (!parts.TryGetValue("FREQ", out var frequency)) return null;
        frequency = frequency.ToUpperInvariant();
        if (frequency is not ("DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY")) return null;

        var interval = parts.TryGetValue("INTERVAL", out var i) && int.TryParse(i, out var parsedInterval) ? parsedInterval : 1;
        int? count = parts.TryGetValue("COUNT", out var c) && int.TryParse(c, out var parsedCount) ? parsedCount : null;
        Stamp? until = null;
        if (parts.TryGetValue("UNTIL", out var u))
        {
            try
            {
                var stamp = ParseDate(u, new Dictionary<string, string>());
                // A bare date includes that whole day.
                until = stamp.AllDay ? stamp with { Wall = stamp.Wall.AddTicks(TimeSpan.TicksPerDay - 1) } : stamp;
            }
            catch (FormatException) { }
        }

        var byDay = new HashSet<(int, DayOfWeek)>();
        if (parts.TryGetValue("BYDAY", out var days))
        {
            foreach (var token in days.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var day = Weekday(token.Length >= 2 ? token[^2..] : "");
                if (day is null) continue;
                var ordinalText = token[..^2];
                var ordinal = int.TryParse(ordinalText, out var n) ? n : 0;
                byDay.Add((ordinal, day.Value));
            }
        }

        var weekStart = parts.TryGetValue("WKST", out var ws) ? Weekday(ws) ?? DayOfWeek.Monday : DayOfWeek.Monday;
        return new RecurrenceRule(frequency, interval, count, until, byDay, Numbers("BYMONTHDAY"),
            Numbers("BYMONTH").Where(m => m is >= 1 and <= 12).ToList(),
            Numbers("BYSETPOS"), weekStart);

        List<int> Numbers(string key) => !parts.TryGetValue(key, out var list) ? []
            : list.Split(',').Select(t => int.TryParse(t, out var n) ? n : 0).Where(n => n is not 0 and >= -366 and <= 366).Distinct().ToList();
    }

    private static DayOfWeek? Weekday(string code) => code.ToUpperInvariant() switch
    {
        "MO" => DayOfWeek.Monday, "TU" => DayOfWeek.Tuesday, "WE" => DayOfWeek.Wednesday,
        "TH" => DayOfWeek.Thursday, "FR" => DayOfWeek.Friday, "SA" => DayOfWeek.Saturday,
        "SU" => DayOfWeek.Sunday, _ => null
    };
}
