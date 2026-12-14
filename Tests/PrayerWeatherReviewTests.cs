using Dockhaven.Services;
using Dockhaven.Services.Widgets;
using Xunit;

namespace Dockhaven.Tests;

public class PrayerWeatherReviewTests
{
    [Fact]
    public void PlaceWithoutCountrySurvivesClean()
    {
        var kept = CityResult.Clean(new CityResult("Tristan da Cunha", null, "", "", -37.1, -12.3));
        Assert.NotNull(kept);
        Assert.Equal("", kept!.Country);
        Assert.Null(CityResult.Clean(new CityResult("X", null, "", "", double.NaN, 1)));
        Assert.Null(CityResult.Clean(new CityResult("", null, "Iraq", "IQ", 1, 1)));
    }

    [Fact]
    public void AladhanTimesMoveToThisPcsZone()
    {
        var json = """{"data":{"meta":{"timezone":"Europe/London"},"timings":{}}}""";
        Assert.Equal("Europe/London", PrayerTimes.ParseTimeZoneId(json));
        Assert.Null(PrayerTimes.ParseTimeZoneId("""{"data":{"timings":{}}}"""));
        var times = new Dictionary<string, TimeSpan> { ["Fajr"] = new(5, 0, 0), ["Isha"] = new(19, 30, 0) };
        var baghdad = TimeZoneInfo.FindSystemTimeZoneById("Arab Standard Time"); // UTC+3 all year
        var winter = PrayerTimes.ToLocalTimes(times, new DateTime(2026, 12, 14), "Europe/London", baghdad);
        Assert.Equal(new TimeSpan(8, 0, 0), winter["Fajr"]);
        Assert.Equal(new TimeSpan(22, 30, 0), winter["Isha"]);
        var summer = PrayerTimes.ToLocalTimes(times, new DateTime(2026, 7, 14), "Europe/London", baghdad);
        Assert.Equal(new TimeSpan(7, 0, 0), summer["Fajr"]);
        Assert.Same(times, PrayerTimes.ToLocalTimes(times, new DateTime(2026, 7, 14), "Not/AZone", baghdad));
        Assert.Same(times, PrayerTimes.ToLocalTimes(times, new DateTime(2026, 7, 14), null, baghdad));
    }

    [Fact]
    public void CreateFetchWithoutAnEntryDoesNotThrow()
    {
        var key = PrayerSchedule.KeyFor(DateTime.Today, "Nowhere", "", "");
        var fetch = PrayerSchedule.CreateFetch(key, DateTime.Today, "Nowhere", "", null);
        Assert.NotNull(fetch);
    }

    [Fact]
    public void PreciseLocationIsOnlyUsedForItsOwnCity()
    {
        var amarah = new CityResult("Amarah", "Maysan", "Iraq", "IQ", 31.8, 47.1);
        Assert.Same(amarah, PrayerSchedule.LocationFor(amarah, "amarah", "Iraq"));
        Assert.Same(amarah, PrayerSchedule.LocationFor(amarah, "Amarah", ""));
        Assert.Null(PrayerSchedule.LocationFor(amarah, "Basra", "Iraq"));
        Assert.Null(PrayerSchedule.LocationFor(null, "Amarah", "Iraq"));
    }

    [Theory]
    [InlineData("Kut", "العراق", "en", "ar")]
    [InlineData("Kut", "Iraq", "ar", "en")]
    [InlineData("Kut", "", "ar", "ar")]
    [InlineData("Kut", "", "en", "en")]
    [InlineData("الكوت", "", "en", "ar")]
    public void GeocodeLanguageFollowsTheSavedText(string name, string country, string ui, string expected) =>
        Assert.Equal(expected, WeatherService.GeocodeLanguage(name, country, ui));

    [Fact]
    public void OpenMeteoUsesThisPcsZone()
    {
        Assert.Equal("Asia%2FBaghdad", WeatherService.ZoneParameter(TimeZoneInfo.FindSystemTimeZoneById("Arabic Standard Time")));
    }
}
