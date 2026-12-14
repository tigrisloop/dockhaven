using System.IO;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class PrayerSettingsTests
{
    [Fact]
    public void PartialPrayerLocationIsDroppedOnLoad()
    {
        var prefs = Preferences.Parse("""{ "PrayerLocation": { "Name": null, "Country": null, "Latitude": 31.8, "Longitude": 47.1 } }""");
        Assert.NotNull(prefs);
        Assert.Null(prefs!.PrayerLocation);
    }

    [Theory]
    [InlineData("""{ "PrayerLocation": { "Name": "Amarah", "Latitude": 31.8, "Longitude": 47.1 } }""")]
    [InlineData("""{ "PrayerLocation": { "Name": "Amarah", "Country": "Iraq", "Latitude": 500, "Longitude": 47.1 } }""")]
    [InlineData("""{ "PrayerLocation": { "Name": "  ", "Country": "Iraq", "Latitude": 31.8, "Longitude": 47.1 } }""")]
    public void IncompleteOrImpossiblePlacesAreRejected(string json) =>
        Assert.Null(Preferences.Parse(json)!.PrayerLocation);

    [Theory]
    [InlineData("0", null)]
    [InlineData(null, "0")]
    [InlineData(null, null)]
    [InlineData("null", "0")]
    [InlineData("0", "null")]
    public void SavedPlaceRequiresBothCoordinates(string? latitude, string? longitude)
    {
        var coordinates = (latitude is null ? "" : $",\"Latitude\":{latitude}") +
                          (longitude is null ? "" : $",\"Longitude\":{longitude}");
        var prefs = Preferences.Parse($$"""{ "PrayerLocation": { "Name": "Test", "Country": "Test"{{coordinates}} } }""");
        Assert.Null(prefs!.PrayerLocation);
    }

    [Fact]
    public void ExplicitZeroCoordinatesAreAccepted()
    {
        var prefs = Preferences.Parse("""{ "PrayerLocation": { "Name": "Test", "Country": "Test", "Latitude": 0, "Longitude": 0 } }""");
        Assert.NotNull(prefs!.PrayerLocation);
        Assert.Equal(0, prefs.PrayerLocation.Latitude);
        Assert.Equal(0, prefs.PrayerLocation.Longitude);
    }

    [Fact]
    public void NullCityAndCountryFallBackAndNeverReachTheKey()
    {
        var prefs = Preferences.Parse("""{ "PrayerCity": null, "PrayerCountry": null }""")!;
        Assert.Equal("Baghdad", prefs.PrayerCity);
        Assert.Equal("", prefs.PrayerCountry);
        // Startup builds this key before any fetch error handling.
        var key = PrayerSchedule.KeyFor(new DateTime(2026, 12, 14), prefs.PrayerCity, prefs.PrayerCountry, PrayerSchedule.LocationKey(prefs.PrayerLocation));
        Assert.Contains("Baghdad", key);
    }

    [Fact]
    public void ACompletePlaceSurvivesWithNullCountryCodeRepaired()
    {
        var prefs = Preferences.Parse("""{ "PrayerLocation": { "Name": "Amarah", "Country": "Iraq", "CountryCode": null, "Latitude": 31.8, "Longitude": 47.1 } }""")!;
        Assert.Equal("Amarah", prefs.PrayerLocation!.Name);
        Assert.Equal("", prefs.PrayerLocation.CountryCode);
        Assert.False(string.IsNullOrEmpty(PrayerSchedule.LocationKey(prefs.PrayerLocation)));
    }

    [Fact]
    public void KeysTolerateNullParts()
    {
        Assert.NotNull(PrayerSchedule.KeyFor(DateTime.Today, null, null, ""));
        Assert.Equal("", PrayerSchedule.LocationKey(null));
    }

    [Fact]
    public void WidgetStoreRepairsNullPrayerCityAndCountry()
    {
        var path = Path.Combine(Path.GetTempPath(), "dockhaven-prayer-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """{ "Widgets": { "PrayerCity": null, "PrayerCountry": null } }""");
            var (settings, error) = new DockSettingsStore(path).Load();
            Assert.Null(error);
            Assert.Equal("Baghdad", settings.WidgetOptions.PrayerCity);
            Assert.Equal("", settings.WidgetOptions.PrayerCountry);
        }
        finally { File.Delete(path); }
    }
}
