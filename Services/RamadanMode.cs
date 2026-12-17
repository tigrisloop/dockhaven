namespace Dockhaven.Services;

/// <summary>
/// Ramadan countdown: time to iftar (Maghrib) while fasting, time to imsak (Fajr minus a user-set number of minutes) after it,
/// and the fasting day number. Pure, so the time maths can be tested.
/// </summary>
public static class RamadanMode
{
    public enum Target { Imsak, Iftar }

    public sealed record State(Target Next, TimeSpan Remaining, int FastingDay, bool Fasting);

    /// <summary>
    /// <paramref name="today"/> holds today's times by prayer name (needs Fajr and Maghrib); <paramref name="tomorrowFajr"/> is used
    /// after Maghrib (today's Fajr when unknown). Null outside Ramadan or when the times are missing. After Maghrib the fasting day
    /// is tomorrow's, so the number moves on with the evening, which is how the month is counted.
    /// </summary>
    public static State? Find(DateTime now, IReadOnlyDictionary<string, TimeSpan> today, TimeSpan? tomorrowFajr, int imsakMinutesBeforeFajr, int hijriAdjust)
    {
        if (!today.TryGetValue("Fajr", out var fajr) || !today.TryGetValue("Maghrib", out var maghrib)) return null;
        var before = TimeSpan.FromMinutes(Math.Clamp(imsakMinutesBeforeFajr, 0, 90));
        var imsak = fajr - before;
        var time = now.TimeOfDay;
        DateTime fastDate;
        Target next;
        TimeSpan remaining;
        bool fasting;
        if (time < imsak) { fastDate = now.Date; next = Target.Imsak; remaining = imsak - time; fasting = false; }
        else if (time < maghrib) { fastDate = now.Date; next = Target.Iftar; remaining = maghrib - time; fasting = true; }
        else
        {
            fastDate = now.Date.AddDays(1);
            next = Target.Imsak;
            remaining = TimeSpan.FromDays(1) - time + (tomorrowFajr ?? fajr) - before;
            fasting = false;
        }
        if (!Hijri.TryOf(fastDate, hijriAdjust, out var date) || date.Month != 9) return null;
        return new State(next, remaining, date.Day, fasting);
    }

    /// <summary>True when the fast of this civil day falls in Ramadan (used to ask once when Ramadan starts).</summary>
    public static bool IsRamadan(DateTime day, int hijriAdjust) => Hijri.TryOf(day, hijriAdjust, out var date) && date.Month == 9;

    /// <summary>Hijri year of the Ramadan the day belongs to, for "asked once per Ramadan"; 0 outside Ramadan.</summary>
    public static int RamadanYear(DateTime day, int hijriAdjust) => Hijri.TryOf(day, hijriAdjust, out var date) && date.Month == 9 ? date.Year : 0;

    /// <summary>"1:05" for 1 h 5 min; the same shape as the prayer countdown.</summary>
    public static string Countdown(TimeSpan remaining) => NextPrayer.Countdown(remaining);

    /// <summary>The dua text the user wrote, cut to a safe length with control characters removed.</summary>
    public static string CleanDua(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var clean = new string(text.Where(c => !char.IsControl(c) || c == '\n').ToArray()).Trim();
        return clean.Length <= 200 ? clean : clean[..200];
    }
}
