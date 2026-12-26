using System.Globalization;
using System.Text.RegularExpressions;
using Dockhaven.Widgets;

namespace Dockhaven.Services;

/// <summary>
/// "9am Baghdad in London", "time in Tokyo", "days until 1 March", "30 days from now". The question words are English; city names
/// are those of <see cref="WorldCities"/>, written in full, and month names also those of the Windows region. All of it works offline.
/// </summary>
internal static class DateAndZoneQuery
{
    private static readonly Regex Zoned = new(@"^(?<time>noon|midnight|now|time|\d{1,2}(?:[:.]\d{2})?\s*(?:am|pm)|\d{1,2}:\d{2})\s+(?<rest>.+)$", RegexOptions.Compiled);
    private static readonly Regex Clock = new(@"^(?<h>\d{1,2})(?:[:.](?<m>\d{2}))?\s*(?<half>am|pm)?$", RegexOptions.Compiled);
    private static readonly Regex Connector = new(@"(?<!\S)(in|to)(?!\S)", RegexOptions.Compiled);
    private static readonly Regex Counted = new(@"^days? (?<way>until|till|to|since) (?<date>.+)$", RegexOptions.Compiled);
    private static readonly Regex Offset = new(@"^(?<n>\d{1,5}) (?<unit>day|week|month|year)s? (?<way>from now|from today|ago)$", RegexOptions.Compiled);
    private static readonly Regex Iso = new(@"^\d{4}-\d{1,2}-\d{1,2}$", RegexOptions.Compiled);
    private static readonly Regex Numeric = new(@"^(?<a>\d{1,2})[/.](?<b>\d{1,2})(?:[/.](?<year>\d{4}))?$", RegexOptions.Compiled);
    private static readonly Regex DayMonth = new(@"^(?<day>\d{1,2})(?:st|nd|rd|th)? (?<month>[^\d]+?)(?: (?<year>\d{4}))?$", RegexOptions.Compiled);
    private static readonly Regex MonthDay = new(@"^(?<month>[^\d]+?) (?<day>\d{1,2})(?:st|nd|rd|th)?(?: (?<year>\d{4}))?$", RegexOptions.Compiled);

    // Short forms that are several time zones ("IST") or only by chance a place ("Est" in Burkina Faso, "Usa" in Japan).
    private static readonly HashSet<string> NoPlace = new(StringComparer.Ordinal)
    {
        "ist", "est", "edt", "cst", "cdt", "mst", "mdt", "pst", "pdt", "bst", "ast", "cet", "cest", "eet", "usa"
    };

    internal static CalcAnswer? Answer(string text, TimeProvider clock)
    {
        if (text.Length > CalcEngine.MaxLength) return null;
        // A comma is only punctuation here ("March 1, 2027").
        var words = CalcEngine.AsciiDigits(text).Replace(',', ' ').ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var typed = string.Join(' ', words);
        var today = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), clock.LocalTimeZone).Date;
        if (Counted.Match(typed) is { Success: true } counted) return Count(counted, today);
        if (Offset.Match(typed) is { Success: true } offset) return Move(offset, today);
        return Zoned.Match(typed) is { Success: true } zoned ? Elsewhere(zoned, clock) : null;
    }

    private static CalcAnswer? Elsewhere(Match zoned, TimeProvider clock)
    {
        var asked = zoned.Groups["time"].Value;
        var now = asked is "now" or "time";
        TimeSpan time = default;
        if (asked == "noon") time = TimeSpan.FromHours(12);
        else if (!now && asked != "midnight")
        {
            var parts = Clock.Match(asked);
            var hour = int.Parse(parts.Groups["h"].Value, CultureInfo.InvariantCulture);
            var minute = parts.Groups["m"].Success ? int.Parse(parts.Groups["m"].Value, CultureInfo.InvariantCulture) : 0;
            var half = parts.Groups["half"].Value;
            if (minute > 59 || (half.Length > 0 ? hour is < 1 or > 12 : hour > 23)) return null;
            if (half.Length > 0) hour = hour % 12 + (half == "pm" ? 12 : 0);
            time = new TimeSpan(hour, minute, 0);
        }

        var rest = zoned.Groups["rest"].Value;
        foreach (Match split in Connector.Matches(rest))
        {
            var from = rest[..split.Index].Trim();
            if (from.StartsWith("in ", StringComparison.Ordinal)) from = from[3..];
            if (now && from.Length > 0) continue;
            WorldCities.City? source = null;
            if (from.Length > 0 && (source = City(from)) is null) continue;
            if (City(rest[(split.Index + split.Length)..].Trim()) is not { } target) continue;
            var here = clock.LocalTimeZone;
            var sourceZone = here;
            if (source is { } city && !TimeZoneInfo.TryFindSystemTimeZoneById(city.Zone, out sourceZone!)) return null;
            if (!TimeZoneInfo.TryFindSystemTimeZoneById(target.Zone, out var targetZone)) return null;

            var utc = clock.GetUtcNow().UtcDateTime;
            DateTime sourceTime;
            if (now) sourceTime = TimeZoneInfo.ConvertTimeFromUtc(utc, sourceZone);
            else
            {
                // Today where the time was asked, with that day's own daylight saving.
                sourceTime = TimeZoneInfo.ConvertTimeFromUtc(utc, sourceZone).Date + time;
                if (sourceZone.IsInvalidTime(sourceTime)) sourceTime = sourceTime.AddHours(1);   // the hour the clocks skip
                utc = TimeZoneInfo.ConvertTimeToUtc(sourceTime, sourceZone);
            }
            var there = TimeZoneInfo.ConvertTimeFromUtc(utc, targetZone);
            var culture = CultureInfo.CurrentCulture;
            var shown = there.ToString("t", culture);
            var day = there.Date == sourceTime.Date ? "" : " · " + there.ToString("d MMM", culture);
            // With the country: two cities share many a name, and the biggest one was taken.
            var asWas = sourceTime.ToString("t", culture) + (source is { } named ? " " + WorldCities.Describe(named) : "");
            return new($"{shown}{day} · {WorldCities.Describe(target)}", now ? "" : asWas, shown);
        }
        return null;
    }

    private static WorldCities.City? City(string name)
    {
        if (name is "utc" or "gmt")
        {
            var zone = name.ToUpperInvariant();
            return new("utc", zone, zone, zone, "UTC");
        }
        return name.Length < 3 || NoPlace.Contains(name) ? null : WorldCities.Named(name);
    }

    private static CalcAnswer? Count(Match counted, DateTime today)
    {
        var since = counted.Groups["way"].Value == "since";
        if (Date(counted.Groups["date"].Value, today, since) is not { } date) return null;
        var days = (since ? today - date : date - today).Days;
        if (days < 0) return null;
        return new(UiText.Plural("CalcDays", days), date.ToString("D", CultureInfo.CurrentCulture), days.ToString(CultureInfo.InvariantCulture));
    }

    private static CalcAnswer? Move(Match offset, DateTime today)
    {
        var n = int.Parse(offset.Groups["n"].Value, CultureInfo.InvariantCulture) * (offset.Groups["way"].Value == "ago" ? -1 : 1);
        try
        {
            var date = offset.Groups["unit"].Value switch
            {
                "day" => today.AddDays(n),
                "week" => today.AddDays(7.0 * n),
                "month" => today.AddMonths(n),
                _ => today.AddYears(n)
            };
            var shown = date.ToString("D", CultureInfo.CurrentCulture);
            return new(shown, "", shown);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;   // past the calendar's end
        }
    }

    /// <summary>A typed date. Without a year it is the next one from today, or with <paramref name="past"/> the last one.</summary>
    private static DateTime? Date(string text, DateTime today, bool past)
    {
        var culture = CultureInfo.CurrentCulture;
        if (Iso.IsMatch(text))
            return DateTime.TryParseExact(text, "yyyy-M-d", CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso) ? iso : null;

        int day, month;
        string year;
        if (Numeric.Match(text) is { Success: true } numeric)
        {
            var pattern = culture.DateTimeFormat.ShortDatePattern;
            var monthFirst = pattern.IndexOf('M') < pattern.IndexOf('d');
            day = int.Parse(numeric.Groups[monthFirst ? "b" : "a"].Value, CultureInfo.InvariantCulture);
            month = int.Parse(numeric.Groups[monthFirst ? "a" : "b"].Value, CultureInfo.InvariantCulture);
            year = numeric.Groups["year"].Value;
        }
        else
        {
            var named = DayMonth.Match(text);
            if (!named.Success) named = MonthDay.Match(text);
            if (!named.Success) return null;
            day = int.Parse(named.Groups["day"].Value, CultureInfo.InvariantCulture);
            month = Month(named.Groups["month"].Value, culture);
            year = named.Groups["year"].Value;
        }
        if (month is < 1 or > 12 || day < 1) return null;

        if (year.Length > 0)
        {
            var given = int.Parse(year, CultureInfo.InvariantCulture);
            return given is >= 1 and <= 9999 && day <= DateTime.DaysInMonth(given, month) ? new DateTime(given, month, day) : null;
        }
        // Eight years reach the next 29 February from anywhere.
        for (var step = 0; step <= 8; step++)
        {
            var y = today.Year + (past ? -step : step);
            if (day > DateTime.DaysInMonth(y, month)) continue;
            var date = new DateTime(y, month, day);
            if (past ? date <= today : date >= today) return date;
        }
        return null;
    }

    private static int Month(string name, CultureInfo culture)
    {
        // A region with another calendar (Hijri) numbers other months under these names.
        CultureInfo[] cultures = culture.DateTimeFormat.Calendar is GregorianCalendar ? [CultureInfo.InvariantCulture, culture] : [CultureInfo.InvariantCulture];
        foreach (var from in cultures)
        {
            var format = from.DateTimeFormat;
            foreach (var names in (string[][])[format.MonthNames, format.MonthGenitiveNames, format.AbbreviatedMonthNames])
                for (var i = 0; i < 12; i++)
                    if (names[i].Length > 0 && culture.CompareInfo.Compare(name.TrimEnd('.'), names[i].TrimEnd('.'), CompareOptions.IgnoreCase) == 0)
                        return i + 1;
        }
        return 0;
    }
}
