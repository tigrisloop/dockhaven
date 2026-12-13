using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>
/// Reference: Aladhan's date converter (https://api.aladhan.com/v1/timings/15-03-2026?latitude=33.3152&amp;longitude=44.3661&amp;method=3,
/// fetched 2026-12-11) reports 15 Mar 2026 as 26-09-1447 (calendar HJCoSA, Umm al-Qura based). 1 Ramadan 1446 = 1 March 2025 is the
/// published Umm al-Qura date for the start of Ramadan 1446.
/// </summary>
[Xunit.Collection("TimeFormat")] // these tests change the process-wide language setting, so they must not overlap
public class HijriTests : IDisposable
{
    public HijriTests() => TimeFormat.ArabicOverride = false;
    public void Dispose() => TimeFormat.ArabicOverride = null;

    [Fact]
    public void KnownDates()
    {
        Assert.True(Hijri.TryOf(new DateTime(2026, 3, 15), 0, out var date));
        Assert.Equal((1447, 9, 26), date);
        Assert.True(Hijri.TryOf(new DateTime(2025, 3, 1), 0, out date));
        Assert.Equal((1446, 9, 1), date);
    }

    [Fact]
    public void AdjustMovesTheDate()
    {
        Assert.True(Hijri.TryOf(new DateTime(2026, 3, 15), 1, out var plus));
        Assert.Equal((1447, 9, 27), plus);
        Assert.True(Hijri.TryOf(new DateTime(2026, 3, 15), -2, out var minus));
        Assert.Equal((1447, 9, 24), minus);
    }

    [Fact]
    public void OutOfRangeDateFails() => Assert.False(Hijri.TryOf(new DateTime(1800, 1, 1), 0, out _));

    [Fact]
    public void FormatsEnglishAndArabic()
    {
        Assert.Equal("26 Ramadan 1447", Hijri.Format(new DateTime(2026, 3, 15), 0, arabic: false));
        TimeFormat.ArabicOverride = true;
        Assert.Equal("٢٦ رمضان ١٤٤٧", Hijri.Format(new DateTime(2026, 3, 15), 0, arabic: true));
        Assert.Equal("", Hijri.Format(new DateTime(1800, 1, 1), 0, arabic: false));
    }

    [Fact]
    public void DaysUntilCountsToTheNextOccurrence()
    {
        var ramadan1 = new DateTime(2025, 3, 1);
        Assert.Equal(0, Hijri.DaysUntil(ramadan1, 9, 1, 0));
        Assert.Equal(1, Hijri.DaysUntil(ramadan1.AddDays(-1), 9, 1, 0));
        Assert.Equal(10, Hijri.DaysUntil(ramadan1.AddDays(-10), 9, 1, 0));
        // The day after Ramadan 1 has gone, so the next one is a lunar year (354 or 355 days) away.
        Assert.InRange(Hijri.DaysUntil(ramadan1.AddDays(1), 9, 1, 0), 352, 356);
        Assert.Equal(-1, Hijri.DaysUntil(new DateTime(1800, 1, 1), 9, 1, 0));
    }

    [Fact]
    public void NextOccasionSaysWhichAndWhen()
    {
        var eightDaysBefore = new DateTime(2025, 3, 1).AddDays(-8);
        Assert.Equal("Ramadan begins in 8 days", Hijri.NextOccasion(eightDaysBefore, 0, arabic: false));
        Assert.Equal("Ramadan begins tomorrow", Hijri.NextOccasion(new DateTime(2025, 2, 28), 0, arabic: false));
        Assert.Equal("Ramadan begins today", Hijri.NextOccasion(new DateTime(2025, 3, 1), 0, arabic: false));
        // 1 Ramadan 1446 + 3 days: nothing within 40 days (Eid al-Fitr is 1 Shawwal, about 27 days later, so it is found).
        Assert.StartsWith("Eid al-Fitr", Hijri.NextOccasion(new DateTime(2025, 3, 4), 0, arabic: false));
    }

    [Fact]
    public void CountdownListsRamadanAndMuharram()
    {
        var text = Hijri.Countdown(new DateTime(2025, 2, 28), 0, arabic: false);
        Assert.StartsWith("Ramadan tomorrow · Muharram in ", text);
    }
}
