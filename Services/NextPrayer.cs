namespace Dockhaven.Services;

/// <summary>The next of the five prayers and how long until it. Pure, so it can be tested.</summary>
public static class NextPrayer
{
    private static readonly string[] Order = ["Fajr", "Dhuhr", "Asr", "Maghrib", "Isha"];

    /// <summary>
    /// <paramref name="today"/> are today's times (time of day by prayer name); <paramref name="tomorrowFajr"/> is used after Isha
    /// (today's Fajr is used when it is not known). Null when today's times have no prayer in them.
    /// </summary>
    public static (string Name, TimeSpan Remaining)? Find(DateTime now, IReadOnlyDictionary<string, TimeSpan> today, TimeSpan? tomorrowFajr = null)
    {
        foreach (var name in Order)
            if (today.TryGetValue(name, out var at) && now.TimeOfDay < at) return (name, at - now.TimeOfDay);
        var fajr = tomorrowFajr ?? (today.TryGetValue("Fajr", out var f) ? f : (TimeSpan?)null);
        return fajr is { } tomorrow ? ("Fajr", TimeSpan.FromDays(1) - now.TimeOfDay + tomorrow) : null;
    }

    /// <summary>"1:05" for 1 h 5 min, "12 min" under an hour is shown as "0:12" so the width stays stable.</summary>
    public static string Countdown(TimeSpan remaining)
    {
        var minutes = (int)Math.Ceiling(Math.Max(0, remaining.TotalMinutes));
        return $"{minutes / 60}:{minutes % 60:00}";
    }
}
