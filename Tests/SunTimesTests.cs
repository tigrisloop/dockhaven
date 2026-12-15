using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class SunTimesTests
{
    // Baghdad: 33.3152 N, 44.3661 E, UTC+3 all year. On 2026-06-21 the sun rises about 04:52 and sets about 19:17 (checked by hand: cos H = (sin -0.833 - sin lat sin decl) / (cos lat cos decl) gives a day of 14 h 22 min, solar noon 12:04).
    private const double Lat = 33.3152, Lon = 44.3661;

    private static DateTime Utc(int y, int mo, int d, int h, int mi) => new(y, mo, d, h, mi, 0, DateTimeKind.Utc);

    [Fact]
    public void NoonIsDaylightAndMidnightIsNot()
    {
        Assert.True(SunTimes.IsDaylight(Utc(2026, 6, 21, 9, 0), Lat, Lon));   // 12:00 local
        Assert.False(SunTimes.IsDaylight(Utc(2026, 6, 21, 21, 0), Lat, Lon)); // 00:00 local
    }

    [Fact]
    public void SummerSolsticeSunriseAndSunsetAreWithinTenMinutesOfTheHandCalculatedTimes()
    {
        var rise = SunTimes.NextChange(Utc(2026, 6, 21, 0, 0), Lat, Lon)!.Value.AddHours(3);
        Assert.InRange(rise.TimeOfDay.TotalMinutes, 4 * 60 + 42, 5 * 60 + 2);
        var set = SunTimes.NextChange(rise.AddHours(-3).AddMinutes(5), Lat, Lon)!.Value.AddHours(3);
        Assert.InRange(set.TimeOfDay.TotalMinutes, 19 * 60 + 7, 19 * 60 + 27);
    }

    [Fact]
    public void WinterDaysAreShorterThanSummerDays()
    {
        static double DayLength(int month)
        {
            var rise = SunTimes.NextChange(Utc(2026, month, 21, 0, 0), Lat, Lon)!.Value;
            var set = SunTimes.NextChange(rise.AddMinutes(5), Lat, Lon)!.Value;
            return (set - rise).TotalHours;
        }
        Assert.InRange(DayLength(6), 14.2, 14.5);
        Assert.InRange(DayLength(12), 9.9, 10.5);
    }

    [Fact]
    public void WorksOnTheOtherSideOfTheDateLine()
    {
        // Auckland (36.85 S, 174.76 E, UTC+12 in June): noon local is midnight UTC.
        Assert.True(SunTimes.IsDaylight(Utc(2026, 6, 21, 0, 0), -36.85, 174.76));
        Assert.False(SunTimes.IsDaylight(Utc(2026, 6, 21, 12, 0), -36.85, 174.76));
        // Honolulu (21.3 N, -157.86 E): local noon is 22:00 UTC.
        Assert.True(SunTimes.IsDaylight(Utc(2026, 6, 21, 22, 0), 21.3, -157.86));
    }

    [Fact]
    public void PolarDayAndPolarNightHaveNoChange()
    {
        // Tromso, 69.65 N: midnight sun in June, no sun in December.
        Assert.True(SunTimes.IsDaylight(Utc(2026, 6, 21, 23, 0), 69.65, 18.96));
        Assert.Null(SunTimes.NextChange(Utc(2026, 6, 20, 0, 0), 69.65, 18.96));
        Assert.False(SunTimes.IsDaylight(Utc(2026, 12, 21, 11, 0), 69.65, 18.96));
        Assert.Null(SunTimes.NextChange(Utc(2026, 12, 20, 0, 0), 69.65, 18.96));
    }

    [Fact]
    public void NextChangeIsAlwaysInTheFutureAndFlipsTheState()
    {
        var from = Utc(2026, 3, 1, 4, 30);
        var next = SunTimes.NextChange(from, Lat, Lon)!.Value;
        Assert.True(next > from);
        Assert.NotEqual(SunTimes.IsDaylight(from, Lat, Lon), SunTimes.IsDaylight(next, Lat, Lon));
    }
}
