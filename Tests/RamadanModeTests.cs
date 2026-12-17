using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class RamadanModeTests
{
    // 1448 Ramadan starts about 2027-02-08 (Umm al-Qura); the tests pick the days from Hijri itself.
    private static readonly IReadOnlyDictionary<string, TimeSpan> Times = new Dictionary<string, TimeSpan>
    { ["Fajr"] = new(5, 0, 0), ["Maghrib"] = new(17, 30, 0) };

    private static DateTime FirstRamadanDay()
    {
        var day = new DateTime(2027, 1, 20);
        while (!(Hijri.TryOf(day, 0, out var d) && d.Month == 9 && d.Day == 1)) day = day.AddDays(1);
        return day;
    }

    [Fact]
    public void DaytimeCountsDownToIftar()
    {
        var day = FirstRamadanDay().AddDays(2);
        var state = RamadanMode.Find(day.AddHours(12), Times, null, 10, 0)!;
        Assert.Equal(RamadanMode.Target.Iftar, state.Next);
        Assert.True(state.Fasting);
        Assert.Equal(TimeSpan.FromHours(5.5), state.Remaining);
        Assert.Equal(3, state.FastingDay);
    }

    [Fact]
    public void BeforeImsakCountsDownToImsakMinutesBeforeFajr()
    {
        var day = FirstRamadanDay().AddDays(2);
        var state = RamadanMode.Find(day.AddHours(4), Times, null, 10, 0)!;
        Assert.Equal(RamadanMode.Target.Imsak, state.Next);
        Assert.False(state.Fasting);
        Assert.Equal(TimeSpan.FromMinutes(50), state.Remaining);
        Assert.Equal(3, state.FastingDay);
    }

    [Fact]
    public void AfterMaghribCountsAcrossMidnightToTomorrowsImsakAndMovesTheDayOn()
    {
        var day = FirstRamadanDay().AddDays(2);
        var state = RamadanMode.Find(day.AddHours(23), Times, new TimeSpan(4, 58, 0), 10, 0)!;
        Assert.Equal(RamadanMode.Target.Imsak, state.Next);
        Assert.Equal(4, state.FastingDay);
        Assert.Equal(TimeSpan.FromHours(1) + new TimeSpan(4, 48, 0), state.Remaining);
    }

    [Fact]
    public void LastEveningOfShabanIsNotRamadanButTheEveningBeforeTheFirstFastIs()
    {
        var first = FirstRamadanDay();
        Assert.Null(RamadanMode.Find(first.AddDays(-2).AddHours(12), Times, null, 10, 0));
        var eve = RamadanMode.Find(first.AddDays(-1).AddHours(20), Times, null, 10, 0);
        Assert.NotNull(eve);
        Assert.Equal(1, eve!.FastingDay);
    }

    [Fact]
    public void AdjustedHijriDateMovesTheStart()
    {
        var first = FirstRamadanDay();
        // +1 shifts the Hijri date a day forward, so Ramadan is seen one day earlier.
        Assert.NotNull(RamadanMode.Find(first.AddDays(-1).AddHours(12), Times, null, 10, 1));
        Assert.Null(RamadanMode.Find(first.AddDays(-1).AddHours(12), Times, null, 10, 0));
    }

    [Fact]
    public void MissingTimesGiveNothing() =>
        Assert.Null(RamadanMode.Find(FirstRamadanDay().AddHours(12), new Dictionary<string, TimeSpan>(), null, 10, 0));

    [Fact]
    public void ImsakMinutesAreClampedTo90()
    {
        var day = FirstRamadanDay().AddDays(1);
        var state = RamadanMode.Find(day.AddHours(1), Times, null, 500, 0)!;
        Assert.Equal(TimeSpan.FromMinutes(5 * 60 - 90 - 60), state.Remaining);
    }

    [Fact]
    public void DuaIsCleanedAndCut()
    {
        Assert.Equal("", RamadanMode.CleanDua("   "));
        Assert.Equal("abc", RamadanMode.CleanDua(" a\u0007bc "));
        Assert.Equal(200, RamadanMode.CleanDua(new string('x', 500)).Length);
    }
}

public class RamadanSettingsTests
{
    [Fact]
    public void OldSettingsLoadWithRamadanOffAndTenMinutes()
    {
        var prefs = Preferences.Parse("{\"Size\":40}")!;
        Assert.False(prefs.RamadanMode);
        Assert.Equal(10, prefs.RamadanImsakMinutes);
        Assert.Equal("", prefs.RamadanDua);
    }

    [Fact]
    public void BadRamadanValuesAreRepaired()
    {
        var prefs = Preferences.Parse("{\"RamadanImsakMinutes\":9999,\"RamadanDua\":null}")!;
        Assert.Equal(90, prefs.RamadanImsakMinutes);
        Assert.Equal("", prefs.RamadanDua);
    }
}
