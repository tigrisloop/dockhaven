using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>
/// Dockhaven does not calculate prayer times: it asks Aladhan and reads the reply. These tests cover that reading and the method table.
/// Fixtures are real Aladhan replies for Baghdad (33.3152 N, 44.3661 E, Asia/Baghdad), 15 March 2026, standard Asr, fetched 2026-12-11:
///   https://api.aladhan.com/v1/timings/15-03-2026?latitude=33.3152&amp;longitude=44.3661&amp;method=3&amp;school=0   (Muslim World League)
///   https://api.aladhan.com/v1/timings/15-03-2026?latitude=33.3152&amp;longitude=44.3661&amp;method=0&amp;school=0   (Shia, Leva Institute, Qum)
/// </summary>
public class PrayerTimesTests
{
    private const string MuslimWorldLeague = """
        {"code":200,"status":"OK","data":{"timings":{"Fajr":"04:51","Sunrise":"06:13","Dhuhr":"12:11","Asr":"15:35","Sunset":"18:10","Maghrib":"18:10","Isha":"19:28","Imsak":"04:41","Midnight":"00:12","Firstthird":"22:11","Lastthird":"02:12"},"meta":{"method":{"id":3}}}}
        """;

    private const string ShiaLeva = """
        {"code":200,"status":"OK","data":{"timings":{"Fajr":"05:01","Sunrise":"06:13","Dhuhr":"12:11","Asr":"15:35","Sunset":"18:10","Maghrib":"18:25","Isha":"19:13","Imsak":"04:51","Midnight":"00:12","Firstthird":"22:11","Lastthird":"02:12"},"meta":{"method":{"id":0}}}}
        """;

    [Fact]
    public void ParsesMuslimWorldLeague()
    {
        var times = PrayerTimes.ParseTimings(MuslimWorldLeague);
        Assert.Equal(PrayerTimes.Fields.Length, times.Count);
        Assert.Equal(new TimeSpan(4, 51, 0), times["Fajr"]);
        Assert.Equal(new TimeSpan(6, 13, 0), times["Sunrise"]);
        Assert.Equal(new TimeSpan(12, 11, 0), times["Dhuhr"]);
        Assert.Equal(new TimeSpan(15, 35, 0), times["Asr"]);
        Assert.Equal(new TimeSpan(18, 10, 0), times["Maghrib"]);
        Assert.Equal(new TimeSpan(19, 28, 0), times["Isha"]);
        Assert.Equal(new TimeSpan(0, 12, 0), times["Midnight"]);
    }

    [Fact]
    public void ParsesShiaLeva()
    {
        var times = PrayerTimes.ParseTimings(ShiaLeva);
        Assert.Equal(new TimeSpan(5, 1, 0), times["Fajr"]);
        Assert.Equal(new TimeSpan(18, 25, 0), times["Maghrib"]);   // the Shia method waits for the red glow to go
        Assert.Equal(new TimeSpan(19, 13, 0), times["Isha"]);
    }

    [Fact]
    public void MethodsDifferWhereTheyShould()
    {
        var sunni = PrayerTimes.ParseTimings(MuslimWorldLeague);
        var shia = PrayerTimes.ParseTimings(ShiaLeva);
        Assert.Equal(sunni["Dhuhr"], shia["Dhuhr"]);
        Assert.True(shia["Maghrib"] > sunni["Maghrib"]);
        Assert.True(shia["Fajr"] > sunni["Fajr"]);
    }

    [Fact]
    public void IgnoresTheUtcOffsetSuffix()
    {
        // Aladhan can answer "04:35 (+03)" when a time zone is asked for.
        var json = MuslimWorldLeague.Replace("\"Fajr\":\"04:51\"", "\"Fajr\":\"04:35 (+03)\"");
        Assert.Equal(new TimeSpan(4, 35, 0), PrayerTimes.ParseTimings(json)["Fajr"]);
    }

    [Fact]
    public void MissingFieldThrows()
    {
        var json = MuslimWorldLeague.Replace("\"Isha\":\"19:28\",", "");
        Assert.Throws<KeyNotFoundException>(() => PrayerTimes.ParseTimings(json));
    }

    [Fact]
    public void MethodTableIsConsistent()
    {
        Assert.Equal(PrayerTimes.Methods.Length, PrayerTimes.Methods.Select(m => m.Id).Distinct().Count());
        Assert.All(PrayerTimes.Methods, m =>
        {
            Assert.False(string.IsNullOrWhiteSpace(m.English));
            Assert.False(string.IsNullOrWhiteSpace(m.Arabic));
        });
        Assert.Equal([0, 7], PrayerTimes.Methods.Where(m => m.Shia).Select(m => m.Id));
        Assert.Equal([3, 4, 5, 2, 1], PrayerTimes.Methods.Where(m => !m.Shia).Select(m => m.Id));
    }

    [Theory]
    [InlineData(0, false, "Shia Ithna-Ashari (Leva Institute, Qum)")]
    [InlineData(3, false, "Sunni - Muslim World League")]
    [InlineData(3, true, "سني - رابطة العالم الإسلامي")]
    [InlineData(999, false, "")]
    public void MethodName(int id, bool arabic, string expected) => Assert.Equal(expected, PrayerTimes.MethodName(id, arabic));
}
