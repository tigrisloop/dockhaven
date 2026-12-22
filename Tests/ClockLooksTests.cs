using System.Globalization;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class ClockLooksTests
{
    private static readonly DateTime Afternoon = new(2026, 12, 20, 17, 3, 9);
    private static readonly DateTime Midnight = new(2026, 12, 20, 0, 5, 0);

    [Fact]
    public void FormatsTwentyFourAndTwelveHours()
    {
        Assert.Equal(new ClockLooks.Parts("17", "03", "", ""), ClockLooks.Format(Afternoon, use12: false, seconds: false, arabicDigits: false));
        Assert.Equal(new ClockLooks.Parts("5", "03", "09", "PM"), ClockLooks.Format(Afternoon, true, true, false));
        Assert.Equal(new ClockLooks.Parts("12", "05", "", "AM"), ClockLooks.Format(Midnight, true, false, false));
        Assert.Equal("00", ClockLooks.Format(Midnight, false, false, false).Hour);
        Assert.Equal("12", ClockLooks.Format(new DateTime(2026, 12, 20, 12, 0, 0), true, false, false).Hour);
    }

    [Theory]
    [InlineData(8, 55, true, false, "08")]
    [InlineData(8, 55, false, false, "08")]
    [InlineData(20, 55, true, false, "08")]
    [InlineData(20, 55, false, false, "20")]
    [InlineData(0, 5, true, false, "12")]
    [InlineData(12, 5, true, false, "12")]
    [InlineData(0, 5, false, false, "00")]
    [InlineData(8, 55, true, true, "٠٨")]
    [InlineData(8, 55, false, true, "٠٨")]
    [InlineData(22, 0, true, true, "١٠")]
    public void TheFlipClockHourAlwaysFillsBothCards(int hour, int minute, bool use12, bool arabic, string cards)
    {
        var now = new DateTime(2026, 12, 20, hour, minute, 0);
        Assert.Equal(cards, ClockLooks.FlipHour(ClockLooks.Format(now, use12, false, arabic).Hour, arabic));
        // Only the cards are padded: Narrator still says "8:55".
        if (hour == 8 && use12) Assert.Equal("8:55 AM", ClockLooks.Spoken(now, true, CultureInfo.GetCultureInfo("en-US")));
    }

    [Fact]
    public void ArabicDigitsAreArabicIndicWithArabicSuffix()
    {
        var parts = ClockLooks.Format(Afternoon, true, true, arabicDigits: true);
        Assert.Equal(new ClockLooks.Parts("٥", "٠٣", "٠٩", "م"), parts);
        Assert.Equal("ص", ClockLooks.Format(Midnight, true, false, true).Suffix);
        Assert.Equal("١٧", ClockLooks.Format(Afternoon, false, false, true).Hour);
    }

    [Fact]
    public void NarratorReadsTheTimeInTheCulturesOwnStyle()
    {
        Assert.Equal("5:03 PM", ClockLooks.Spoken(Afternoon, true, CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal("17:03", ClockLooks.Spoken(Afternoon, false, CultureInfo.GetCultureInfo("en-US")));
    }

    [Fact]
    public void RingFillsWithTheMinutesAndNeverEmpty()
    {
        Assert.Equal(3 / 60d, ClockLooks.RingFraction(Afternoon, false), 6);
        Assert.Equal((3 + 9 / 60d) / 60, ClockLooks.RingFraction(Afternoon, true), 6);
        Assert.Equal(1 / 60d, ClockLooks.RingFraction(new DateTime(2026, 12, 20, 9, 0, 0), false), 6);
        Assert.Equal(59 / 60d, ClockLooks.RingFraction(new DateTime(2026, 12, 20, 9, 59, 0), false), 6);
    }

    [Fact]
    public void HandsAndNightDimming()
    {
        var (hour, minute, second) = ClockLooks.Hands(new DateTime(2026, 12, 20, 3, 30, 15), seconds: true);
        Assert.Equal(105, hour, 6);
        Assert.Equal(181.5, minute, 6);
        Assert.Equal(90, second, 6);
        Assert.Equal(0, ClockLooks.Hands(Afternoon, false).Second);
        Assert.Equal(0.55, ClockLooks.NightDim(new DateTime(2026, 12, 20, 23, 0, 0)));
        Assert.Equal(1, ClockLooks.NightDim(Afternoon));
    }

    [Fact]
    public void TileWidthGrowsWithSizeSecondsAndSuffix()
    {
        Assert.Equal(122, ClockLooks.TileWidth("classic", 120, false, false));
        foreach (var look in ClockLooks.All.Skip(1))
        {
            Assert.True(ClockLooks.TileWidth(look, 120, false, false) > ClockLooks.TileWidth(look, 80, false, false), look);
            Assert.True(ClockLooks.TileWidth(look, 100, true, true) >= ClockLooks.TileWidth(look, 100, false, false), look);
        }
    }

    [Fact]
    public void OptionsAreCleanedAndOldSettingsAreUnchanged()
    {
        Assert.Equal("classic", ClockLooks.Clean("weird"));
        Assert.Equal("neon", ClockLooks.Clean("neon"));
        Assert.Equal("", ClockLooks.CleanColor("red"));
        Assert.Equal("#0A84FF", ClockLooks.CleanColor("#0a84ff"));
        Assert.Equal(100, ClockLooks.CleanSize(95));
        Assert.Equal(120, ClockLooks.CleanSize(999));
        Assert.Equal("default", ClockLooks.CleanFont("comic"));
        var old = System.Text.Json.JsonSerializer.Deserialize<WidgetSettings>("{\"ShowSeconds\":false,\"WeatherCity\":\"Basra\"}")!;
        Assert.Equal(("classic", "", 100, "default", true), (old.ClockLook, old.ClockColor, old.ClockSize, old.ClockFont, old.ClockShadow));
        Assert.False(old.ShowSeconds);
        Assert.Equal("Basra", old.WeatherCity);
    }

    [Fact]
    public void SettingsSurviveASaveAndLoad()
    {
        var chosen = new WidgetSettings { ClockLook = "flip", ClockColor = "#FFB340", ClockSize = 120, ClockFont = "kufi", ClockShadow = false };
        var json = System.Text.Json.JsonSerializer.Serialize(chosen);
        var back = System.Text.Json.JsonSerializer.Deserialize<WidgetSettings>(json)!;
        Assert.Equal(chosen, back);
        Assert.NotEqual(chosen, back with { ClockLook = "lcd" });
        var options = ClockLooks.Options.From(back, use12: true);
        Assert.Equal(new ClockLooks.Options("flip", "#FFB340", 120, "kufi", false, true, back.ShowSeconds), options);
    }

    [Fact]
    public void EveryLookHasItsNameInEnglishAndArabic()
    {
        foreach (var look in ClockLooks.All)
            Assert.True(UiText.Has("ClockLook" + char.ToUpperInvariant(look[0]) + look[1..]), look);
    }
}
