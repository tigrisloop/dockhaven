using System.Globalization;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Times in other cities and counted days, with a fixed clock and zone. Friday 2026-12-25, 08:00 UTC; "here" is Baghdad (+3).</summary>
[Collection("UiText")] // city names and "days" follow the language
public class DateAndZoneQueryTests
{
    private sealed class Clock(DateTimeOffset now, string zone) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.FindSystemTimeZoneById(zone);
    }

    private static CalcAnswer? Ask(string text, string utc = "2026-12-25T08:00:00Z", string zone = "Asia/Baghdad", string culture = "en-US")
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        var language = UiText.Current.Language;
        UiText.Current.SetLanguage(Models.AppLanguage.English);
        try { return DateAndZoneQuery.Answer(text, new Clock(DateTimeOffset.Parse(utc, CultureInfo.InvariantCulture), zone)); }
        finally { UiText.Current.SetLanguage(language); }
    }

    /// <summary>"66 days" in English, as the language writes a count.</summary>
    private static string Days(int days)
    {
        var language = UiText.Current.Language;
        UiText.Current.SetLanguage(Models.AppLanguage.English);
        try { return UiText.Plural("CalcDays", days); }
        finally { UiText.Current.SetLanguage(language); }
    }

    // .NET writes the space before AM/PM as a narrow no-break space in some versions; compared as a plain one.
    private static string Plain(string text) => text.Replace('\u202F', ' ').Replace('\u00A0', ' ');

    [Theory]
    [InlineData("9am Baghdad in London", "6:00 AM · London, United Kingdom")]
    [InlineData("9am بغداد in لندن", "6:00 AM · London, United Kingdom")]
    [InlineData("9:30 pm london to baghdad", "12:30 AM · 26 Dec · Baghdad, Iraq")]   // the next day there
    [InlineData("14:00 london in tokyo", "11:00 PM · Tokyo, Japan")]
    [InlineData("٩am baghdad in london", "6:00 AM · London, United Kingdom")]
    [InlineData("9 am in London", "6:00 AM · London, United Kingdom")]                          // from here
    [InlineData("noon new york to london", "5:00 PM · London, United Kingdom")]
    [InlineData("time in London", "8:00 AM · London, United Kingdom")]
    [InlineData("now in tokyo", "5:00 PM · Tokyo, Japan")]
    public void TimeInAnotherCity(string text, string expected) => Assert.Equal(expected, Plain(Ask(text)!.Value));

    [Fact]
    public void TheTimeSaysWhereItCameFrom() => Assert.Equal("9:00 AM Baghdad, Iraq", Plain(Ask("9am Baghdad in London")!.Detail));

    [Theory]
    [InlineData("2026-07-01T08:00:00Z", "7:00 AM · London, United Kingdom")]   // summer: London is +1, Baghdad stays +3
    [InlineData("2026-12-25T08:00:00Z", "6:00 AM · London, United Kingdom")]
    public void DaylightSavingIsThatDaysOwn(string now, string expected) => Assert.Equal(expected, Plain(Ask("9am baghdad in london", now)!.Value));

    [Theory]
    [InlineData("9am ist in london")]           // three zones, and not the start of "Istanbul"
    [InlineData("9am est in london")]           // a region of Burkina Faso has this name
    [InlineData("9am est in baghdad")]
    [InlineData("9am cet to london")]
    [InlineData("time in usa")]                 // a town in Japan has this name
    [InlineData("time to read")]
    [InlineData("time in lond")]
    [InlineData("9am baghd in london")]
    public void APartOfANameAndAZonesShortFormAreNoCity(string text) => Assert.Null(Ask(text));

    [Theory]
    [InlineData("9am utc in london", "9:00 AM · London, United Kingdom")]
    [InlineData("9am gmt in baghdad", "12:00 PM · Baghdad, Iraq")]
    [InlineData("time in utc", "8:00 AM · UTC")]
    public void UtcAndGmtAreZones(string text, string expected) => Assert.Equal(expected, Plain(Ask(text)!.Value));

    [Theory]
    [InlineData("time in japan", "5:00 PM · Tokyo, Japan")]            // a country: its city, by name
    [InlineData("time in BAGHDAD", "11:00 AM · Baghdad, Iraq")]
    [InlineData("time in طوكيو", "5:00 PM · Tokyo, Japan")]
    public void AWholeNameIsEnough(string text, string expected) => Assert.Equal(expected, Plain(Ask(text)!.Value));

    [Theory]
    [InlineData("time in basra", "Iraq")]          // the region's name; the city is written "Basrah"
    [InlineData("time in zurich", "Switzerland")]  // without the accent
    public void RegionsAndAccentsStillCount(string text, string country) => Assert.EndsWith(country, Ask(text)!.Value);

    [Fact]
    public void ANameThatExistsTwiceSaysWhichCityWasTaken()
    {
        Assert.EndsWith("Venezuela", Ask("time in valencia")!.Value);
        Assert.EndsWith("Venezuela", Ask("9am valencia in london")!.Detail);
    }

    [Theory]
    [InlineData("days until 1 March", 66)]
    [InlineData("days until March 1, 2027", 66)]
    [InlineData("Days till 1st march", 66)]
    [InlineData("days until 2026-12-26", 1)]
    [InlineData("days until 25 december", 0)]           // today
    [InlineData("days until 24 dec", 364)]              // without a year: the next one
    [InlineData("days since 1 December", 24)]
    [InlineData("days since 26 dec", 364)]              // without a year: the last one
    [InlineData("days until ١ march", 66)]
    [InlineData("days until 29 february", 431)]         // 2028-02-29
    public void CountsDays(string text, int days)
    {
        var answer = Ask(text)!;
        Assert.Equal(days.ToString(CultureInfo.InvariantCulture), answer.Copy);
        Assert.Equal(Days(days), answer.Value);
    }

    [Theory]
    [InlineData("en-US", "days until 3/1")]
    [InlineData("en-GB", "days until 1/3")]
    [InlineData("en-GB", "days until 1.3.2027")]
    [InlineData("tr-TR", "days until 1 mart")]
    [InlineData("ar-IQ", "days until ١ آذار")]
    public void ReadsTheRegionsOwnDates(string culture, string text) => Assert.Equal("66", Ask(text, culture: culture)!.Copy);

    [Theory]
    [InlineData("30 days from now", "Sunday, January 24, 2027")]
    [InlineData("2 weeks from today", "Friday, January 8, 2027")]
    [InlineData("1 month ago", "Wednesday, November 25, 2026")]
    [InlineData("1 year from now", "Saturday, December 25, 2027")]
    public void FindsADate(string text, string expected) => Assert.Equal(expected, Ask(text)!.Value);

    [Fact]
    public void TodayIsTheDayHereNotInUtc() =>
        Assert.Equal("65", Ask("days until 1 march", "2026-12-25T22:00:00Z")!.Copy);   // already the 26th in Baghdad

    [Fact]
    public void ADaysAnswerNamesTheDate() => Assert.Equal("Monday, March 1, 2027", Ask("days until 1 march")!.Detail);

    [Theory]
    [InlineData("9 baghdad in london")]         // no time: not am/pm and no colon
    [InlineData("25:00 baghdad in london")]
    [InlineData("13pm baghdad in london")]
    [InlineData("9am xqzvw in london")]
    [InlineData("9am baghdad")]
    [InlineData("time in")]
    [InlineData("days until tomorrow maybe")]
    [InlineData("days until 31 february")]
    [InlineData("days until 1 march 2020")]     // gone: not "until"
    [InlineData("99999999 years from now")]
    [InlineData("99999 years from now")]
    [InlineData("5 miles to km")]
    [InlineData("2+2")]
    public void LeavesTheRestAlone(string text) => Assert.Null(Ask(text));
}
