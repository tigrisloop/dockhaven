using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class NextPrayerTests
{
    private static readonly Dictionary<string, TimeSpan> Day = new()
    {
        ["Fajr"] = new(4, 30, 0), ["Dhuhr"] = new(12, 0, 0), ["Asr"] = new(15, 30, 0), ["Maghrib"] = new(18, 20, 0), ["Isha"] = new(19, 45, 0)
    };

    private static DateTime At(int h, int m) => new DateTime(2026, 12, 16).AddHours(h).AddMinutes(m);

    [Fact]
    public void FindsTheNextOneToday()
    {
        var next = NextPrayer.Find(At(13, 0), Day);
        Assert.Equal("Asr", next!.Value.Name);
        Assert.Equal(TimeSpan.FromMinutes(150), next.Value.Remaining);
    }

    [Fact]
    public void ExactlyAtPrayerTimeMovesOn() => Assert.Equal("Asr", NextPrayer.Find(At(12, 0), Day)!.Value.Name);

    [Fact]
    public void AfterIshaItIsTomorrowsFajr()
    {
        var next = NextPrayer.Find(At(22, 0), Day, new TimeSpan(4, 31, 0));
        Assert.Equal("Fajr", next!.Value.Name);
        Assert.Equal(new TimeSpan(6, 31, 0), next.Value.Remaining);
    }

    [Fact]
    public void BeforeFajrIsTodaysFajr() => Assert.Equal(TimeSpan.FromMinutes(90), NextPrayer.Find(At(3, 0), Day)!.Value.Remaining);

    [Fact]
    public void NoTimesGivesNull() => Assert.Null(NextPrayer.Find(At(10, 0), new Dictionary<string, TimeSpan>()));

    [Theory]
    [InlineData(65, "1:05")]
    [InlineData(12, "0:12")]
    [InlineData(0, "0:00")]
    [InlineData(-5, "0:00")]
    public void CountdownFormat(int minutes, string expected) => Assert.Equal(expected, NextPrayer.Countdown(TimeSpan.FromMinutes(minutes)));
}
