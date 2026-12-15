using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Widgets;
using Xunit;

namespace Dockhaven.Tests;

[Collection("UiText")]
public class WorldCitiesTests : IDisposable
{
    private readonly AppLanguage _before = UiText.Current.Language;
    public WorldCitiesTests() => UiText.Current.SetLanguage(AppLanguage.English);
    public void Dispose() => UiText.Current.SetLanguage(_before);

    [Fact]
    public void TheOldKeysStillResolve()
    {
        foreach (var city in WorldClockWidget.Cities)
        {
            var resolved = WorldCities.Resolve(city.Key);
            Assert.NotNull(resolved);
            Assert.Equal(city.Zone, resolved!.Value.Zone);
        }
        Assert.Null(WorldCities.Resolve("atlantis"));
        Assert.Null(WorldCities.Resolve(null));
        Assert.Null(WorldCities.Resolve("g"));
        Assert.Null(WorldCities.Resolve("g99999999999"));
        Assert.Null(WorldCities.Resolve("g-1"));
    }

    [Fact]
    public void AnyBigCityCanBeFoundAndItsKeyComesBack()
    {
        var found = WorldCities.Search("Baghdad");
        var baghdad = Assert.Single(found, city => city.En == "Baghdad");
        Assert.Equal("g98182", baghdad.Key);
        Assert.Equal(baghdad, WorldCities.Resolve(baghdad.Key));
        Assert.Equal("Asia/Baghdad", baghdad.Zone);
        Assert.Equal("Baghdad, Iraq", WorldCities.Describe(baghdad));
    }

    [Theory]
    [InlineData("karbala")]
    [InlineData("Nasiriyah")]
    [InlineData("Tromso")]
    [InlineData("Reykjavik")]
    [InlineData("Wellington")]
    public void CitiesThatWereNeverInTheOldListAreFound(string name) =>
        Assert.Contains(WorldCities.Search(name), city => city.En.StartsWith(name.Substring(0, 3), StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void AmarahIsFoundInLatinAndArabicDespiteItsApostropheSpelling()
    {
        Assert.Contains(WorldCities.Search("Amarah"), city => city.Key == "g99608");
        Assert.Contains(WorldCities.Search("العمارة"), city => city.Key == "g99608");
        Assert.True(WorldCities.Search("عماره").Any(city => city.Key == "g99608")); // ه typed for ة
    }

    [Fact]
    public void AccentsAndCaseDoNotMatter()
    {
        Assert.Contains(WorldCities.Search("sao paulo"), city => city.En == "São Paulo");
        Assert.Contains(WorldCities.Search("SÃO PAULO"), city => city.En == "São Paulo");
        Assert.Contains(WorldCities.Search("istanbul"), city => city.Key == "istanbul");
    }

    [Fact]
    public void ArabicLettersFindArabicCities()
    {
        Assert.Contains(WorldCities.Search("بغداد"), city => city.En == "Baghdad");
        // Hamza forms are one letter for searching.
        Assert.Contains(WorldCities.Search("اسطنبول"), city => city.Key == "istanbul" || city.En == "Istanbul");
    }

    [Fact]
    public void ACityTheOldListHasIsShownOnceUnderItsOldKey()
    {
        var london = WorldCities.Search("London", 20).Where(city => city.En == "London").ToArray();
        Assert.Single(london, city => city.Key == "london");
        // The other Londons (Canada, USA) are different cities and stay.
        Assert.Contains(london, city => city.Key.StartsWith('g'));
        Assert.DoesNotContain(london, city => city.Key.StartsWith('g') && city.Zone == "Europe/London");
    }

    [Fact]
    public void BiggerPlacesComeFirstAndTheLimitHolds()
    {
        var found = WorldCities.Search("san", 5);
        Assert.Equal(5, found.Count);
        Assert.StartsWith("San", found[0].En, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("   ")]
    public void TooShortAnswersNothing(string? query) => Assert.Empty(WorldCities.Search(query));

    [Fact]
    public void ATooLongOrOddQueryIsHarmless()
    {
        Assert.Empty(WorldCities.Search(new string('x', 500)));
        Assert.Empty(WorldCities.Search("zzzzzzzz"));
        Assert.NotNull(WorldCities.Search("\0\u202E%$"));
    }

    [Fact]
    public void EveryTimeZoneOfTheBigCitiesIsKnownToWindows()
    {
        // Spot check across the biggest places: each one must give a real time (the clock shows a dash otherwise).
        foreach (var name in new[] { "Shanghai", "Tokyo", "Mumbai", "Cairo", "Lagos", "Sydney", "Auckland", "Honolulu", "Kathmandu", "Tehran" })
        {
            var city = WorldCities.Search(name, 1).Single();
            var zone = TimeZoneInfo.FindSystemTimeZoneById(city.Zone);
            Assert.NotNull(zone);
        }
    }

    [Fact]
    public void CuratedCityNamesFollowTheLanguageAndOthersStayLatin()
    {
        UiText.Current.SetLanguage(AppLanguage.Arabic);
        Assert.Equal("لندن", WorldCities.Resolve("london")!.Value.Name);
        Assert.Equal("Baghdad", WorldCities.Resolve("g98182")!.Value.Name);
    }
}
