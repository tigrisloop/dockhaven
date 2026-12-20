using Dockhaven.Services;

namespace Dockhaven.Tests;

public class PlayerLooksTests
{
    [Theory]
    [InlineData("vinyl", "vinyl")]
    [InlineData("CASSETTE", "cassette")]
    [InlineData("card", "card")]
    [InlineData("tape", "card")]
    [InlineData(null, "card")]
    public void UnknownLooksFallBackToTheCard(string? look, string expected) => Assert.Equal(expected, PlayerLooks.Clean(look));

    [Fact]
    public void TheTapeMovesFromTheLeftReelToTheRight()
    {
        var (leftStart, rightStart) = PlayerLooks.TapePacks(0, 10, 20);
        var (leftEnd, rightEnd) = PlayerLooks.TapePacks(1, 10, 20);
        Assert.Equal(20, leftStart); Assert.Equal(10, rightStart);
        Assert.Equal(10, leftEnd); Assert.Equal(20, rightEnd);
        Assert.Equal((15d, 15d), PlayerLooks.TapePacks(0.5, 10, 20));
        Assert.Equal(PlayerLooks.TapePacks(0, 10, 20), PlayerLooks.TapePacks(double.NaN, 10, 20));
    }

    [Theory]
    [InlineData(true, true, true, false, false, true)]
    [InlineData(false, true, true, false, false, false)]  // paused
    [InlineData(true, false, true, false, false, false)]  // hidden
    [InlineData(true, true, false, false, false, false)]  // animations off
    [InlineData(true, true, true, true, false, false)]    // energy saver
    [InlineData(true, true, true, false, true, false)]    // locked
    public void ItMovesOnlyWhenEverythingAllowsIt(bool playing, bool visible, bool animations, bool saver, bool locked, bool moves) =>
        Assert.Equal(moves, PlayerLooks.ShouldMove(playing, visible, animations, saver, locked));
}
