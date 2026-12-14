namespace Dockhaven.Services;

/// <summary>Sizes the clock tile reserves so the dock does not shift as the time ticks.</summary>
internal static class ClockLayout
{
    internal const int Stacked = 0, Compact = 1, Seconds = 2, Analog = 3, Minimal = 4, Dual = 5;
    internal static readonly string[] StyleKeys =
        ["ClockStyleStacked", "ClockStyleCompact", "ClockStyleSeconds", "ClockStyleAnalog", "ClockStyleMinimal", "ClockStyleDual"];

    internal static int ClampStyle(int value) => Math.Clamp(value, Stacked, Dual);

    // All styles keep the same footprint, including the longer date and the city row.
    internal static double TileWidth(int dateStyle) => dateStyle == 3 ? 172 : 122;

    internal static (double Hour, double Minute) HandAngles(DateTime time) =>
        ((time.Hour % 12 + time.Minute / 60d) * 30, (time.Minute + time.Second / 60d) * 6);

    internal static DateTime InZone(DateTimeOffset now, string zone)
    {
        return TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var info)
            ? TimeZoneInfo.ConvertTime(now, info).DateTime : now.DateTime;
    }

    internal static string[] Examples(DateTime now, bool seconds)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo(UiText.Get("CultureName"));
        var date = TimeFormat.Date(now, culture, UiText.Get("ClockDateFormat"));
        var time = TimeFormat.Short(now, seconds);
        var city = Dockhaven.Widgets.WorldClockWidget.Cities.First(c => c.Key == TimeFormat.ClockCity);
        var there = InZone(new DateTimeOffset(now), city.Zone);
        var face = char.ConvertFromUtf32((now.Minute < 30 ? 0x1F550 : 0x1F55C) + (now.Hour + 11) % 12);
        string[] values = [$"{time} / {date}", time, TimeFormat.Short(now, true), face, TimeFormat.Short(now),
            $"{TimeFormat.Short(now)} / {Dockhaven.Widgets.WorldClockWidget.CityName(city)} {TimeFormat.Short(there)}"];
        return StyleKeys.Select((key, i) => $"{UiText.Get(key)}  ·  {values[i]}").ToArray();
    }

    /// <summary>
    /// The width of the time block (the widest sample) and of the suffix block (the widest AM/PM sample in 12-hour mode,
    /// plus the width of two seconds digits when seconds are shown).
    /// </summary>
    internal static (double Time, double Suffix) ReservedWidths(bool use12, bool seconds,
        IReadOnlyList<string> timeSamples, IReadOnlyList<string> suffixSamples,
        Func<string, double> measureTime, Func<string, double> measureSuffix)
    {
        double time = timeSamples.Count == 0 ? 0 : timeSamples.Max(measureTime);
        double suffix = 0;
        if (use12 && suffixSamples.Count > 0) suffix += suffixSamples.Max(measureSuffix);
        if (seconds) suffix += measureSuffix("88");
        return (time, suffix);
    }
}
