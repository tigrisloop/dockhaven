using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class BackgroundPowerTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void TheProgramIsQuietWhenLockedDisplayOffOrBatterySaver(bool paused, bool saver, bool expected) =>
        Assert.Equal(expected, BackgroundPower.ShouldBeEco(paused, saver));

    [Fact]
    public async Task BackgroundWorkRunsAndReturnsItsResult()
    {
        var ran = 0;
        await BackgroundPower.Run(() => ran++);
        Assert.Equal(1, ran);
        Assert.Equal(42, await BackgroundPower.Run(() => 6 * 7));
    }

    [Fact]
    public async Task AFailingJobStillPutsThePoolThreadBack()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => BackgroundPower.Run(() => throw new InvalidOperationException()));
        Assert.Equal(7, await BackgroundPower.Run(() => 7));
    }
}
