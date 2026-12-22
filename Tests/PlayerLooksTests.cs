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
    public void ThereAreTenLooks() => Assert.Equal(10, PlayerLooks.All.Distinct().Count());

    [Theory]
    [InlineData(20, 40, 90)]   // a dark cover colour, as the card is painted with
    [InlineData(250, 245, 200)]
    [InlineData(0, 0, 0)]
    [InlineData(255, 255, 255)]
    [InlineData(255, 0, 0)]
    public void TheAccentIsLightEnoughAndKeepsItsHue(byte r, byte g, byte b)
    {
        var bright = PlayerLooks.Bright(System.Windows.Media.Color.FromRgb(r, g, b));
        var light = (Math.Max(bright.R, Math.Max(bright.G, bright.B)) + Math.Min(bright.R, Math.Min(bright.G, bright.B))) / 510.0;
        Assert.InRange(light, 0.64, 0.68);
        Assert.Equal((Math.Sign(r - g), Math.Sign(g - b)), (Math.Sign(bright.R - bright.G), Math.Sign(bright.G - bright.B)));
    }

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
