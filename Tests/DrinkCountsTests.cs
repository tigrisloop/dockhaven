using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

[Collection("UiText")]
public sealed class DrinkCountsTests
{
    // The test process already runs on its own data folder (TestDataFolder).
    [Fact]
    public void CountsPersistPerDrinkAndResetAtMidnight()
    {
        var day = new DateTime(2026, 12, 20, 9, 0, 0);
        Assert.Equal(1, DrinkCounts.Add("coffee", 1, day));
        Assert.Equal(1, DrinkCounts.Add("water", 1, day));
        Assert.Equal(2, DrinkCounts.Add("coffee", 1, day));
        Assert.Equal(2, DrinkCounts.Get("coffee", day.AddHours(10)));
        Assert.Equal(1, DrinkCounts.Get("water", day));
        Assert.Equal(0, DrinkCounts.Get("coffee", day.AddDays(1)));
        Assert.Equal(0, DrinkCounts.Add("coffee", -5, day.AddDays(1)));
    }

    [Theory]
    [InlineData("17:59", false), InlineData("18:00", true), InlineData("23:30", true), InlineData("05:59", true), InlineData("06:00", false), InlineData("12:00", false)]
    public void QuietFromTheChosenTimeUntilSix(string clock, bool quiet) =>
        Assert.Equal(quiet, DrinkCounts.IsQuiet(DateTime.Today + TimeSpan.Parse(clock), "18:00"));

    [Fact]
    public void BadQuietTimeNeverSilencesAndOldSettingsKeepDefaults()
    {
        Assert.False(DrinkCounts.IsQuiet(new DateTime(2026, 12, 20, 23, 0, 0), "late"));
        Assert.Equal("tea", DrinkCounts.Drink("tea"));
        Assert.Equal("coffee", DrinkCounts.Drink("x"));
        var old = System.Text.Json.JsonSerializer.Deserialize<WidgetSettings>("{\"ReminderKind\":\"water\"}")!;
        Assert.Equal((4, "coffee", "18:00"), (old.CupGoal, old.CupDrink, old.CupsQuietAfter));
    }

    [Fact]
    public void NarratorTextReadsCupsOfGoal()
    {
        var before = UiText.Current.Language;
        try
        {
            UiText.Current.SetLanguage(AppLanguage.English);
            Assert.Equal("2 of 4 cups", UiText.Plural("CupsNarrate", 4, 2));
            Assert.Equal("0 of 1 cup", UiText.Plural("CupsNarrate", 1, 0));
        }
        finally { UiText.Current.SetLanguage(before); }
    }
}
