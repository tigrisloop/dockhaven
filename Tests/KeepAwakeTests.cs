using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class KeepAwakeTests
{
    private static readonly DateTime Now = new(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(30, 30)]
    [InlineData(60, 60)]
    [InlineData(120, 120)]
    public void ATimedRequestEndsAfterItsMinutes(int minutes, int expected) =>
        Assert.Equal(Now.AddMinutes(expected), KeepAwake.EndFor(Now, minutes));

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void UntilTurnedOffNeverEnds(int minutes) => Assert.Null(KeepAwake.EndFor(Now, minutes));

    [Fact]
    public void ItExpiresAtTheEndAndNeverWithoutOne()
    {
        var end = Now.AddMinutes(30);
        Assert.False(KeepAwake.Expired(end, Now.AddMinutes(29)));
        Assert.True(KeepAwake.Expired(end, end));
        Assert.True(KeepAwake.Expired(end, Now.AddHours(5))); // a sleep that outlasts the end still ends it on waking
        Assert.False(KeepAwake.Expired(null, Now.AddDays(30)));
    }

    [Fact]
    public void MinutesLeftRoundUpSoOneMinuteShowsUntilItReallyEnds()
    {
        Assert.Equal(30, KeepAwake.MinutesLeft(Now.AddMinutes(30), Now));
        Assert.Equal(1, KeepAwake.MinutesLeft(Now.AddSeconds(5), Now));
        Assert.Equal(0, KeepAwake.MinutesLeft(Now.AddMinutes(-1), Now));
        Assert.Null(KeepAwake.MinutesLeft(null, Now));
    }

    [Fact]
    public void ChoicesAreThirtyMinutesOneHourTwoHoursAndUntilOff() => Assert.Equal([30, 60, 120, 0], KeepAwake.Choices);

    [Fact]
    public void StartAndStopHoldAndReleaseTheWindowsRequest()
    {
        try
        {
            Assert.True(KeepAwake.Start(30, keepScreenOn: true));
            Assert.True(KeepAwake.Active);
            Assert.True(KeepAwake.KeepScreenOn);
            Assert.NotNull(KeepAwake.EndsAtUtc);
            Assert.True(KeepAwake.Start(0, keepScreenOn: false)); // a second start replaces the first, nothing is left behind
            Assert.Null(KeepAwake.EndsAtUtc);
            Assert.False(KeepAwake.KeepScreenOn);
        }
        finally { KeepAwake.Stop(notify: false); }
        Assert.False(KeepAwake.Active);
        Assert.Null(KeepAwake.EndsAtUtc);
    }
}
