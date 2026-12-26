using System.Windows;
using Dockhaven.Services.Ai;

namespace Dockhaven.Tests;

/// <summary>Where the ring and the box go near the pointer, in pixels of a work area, and which links of an answer are offered.</summary>
public sealed class MarsLayoutTests
{
    // A second screen left of and above the first one: coordinates are negative.
    private static readonly Int32Rect Work = new(-1920, -200, 1920, 1040);

    [Fact]
    public void TheRingIsCentredOnThePointer() =>
        Assert.Equal(new Int32Rect(-1160, 130, 320, 400), MarsLayout.Around(Work, -1000, 290, 320, 400, anchorY: 160));

    [Theory]
    [InlineData(-1919, -199, -1920, -200)]   // top left corner
    [InlineData(-1, 839, -320, 440)]         // bottom right corner
    [InlineData(-1000, 839, -1160, 440)]     // bottom edge
    public void NearAnEdgeTheWholeRingStaysOnTheScreen(int x, int y, int left, int top) =>
        Assert.Equal(new Int32Rect(left, top, 320, 400), MarsLayout.Around(Work, x, y, 320, 400, anchorY: 160));

    [Fact]
    public void TheBoxGoesRightOfAndBelowThePointer() =>
        Assert.Equal(new Int32Rect(-982, 118, 420, 200), MarsLayout.Beside(Work, -1000, 100, 420, 200, mostHeight: 500, offset: 18, rightToLeft: false));

    [Fact]
    public void RightToLeftItGoesToTheLeftOfThePointer() =>
        Assert.Equal(new Int32Rect(-1438, 118, 420, 200), MarsLayout.Beside(Work, -1000, 100, 420, 200, mostHeight: 500, offset: 18, rightToLeft: true));

    [Fact]
    public void NearTheRightAndBottomEdgesItFlipsAndNeverCoversThePointer()
    {
        var box = MarsLayout.Beside(Work, -20, 800, 420, 200, mostHeight: 500, offset: 18, rightToLeft: false);

        Assert.Equal(new Int32Rect(-458, 582, 420, 200), box);
    }

    [Fact]
    public void RightToLeftNearTheLeftEdgeItFlipsToTheRight() =>
        Assert.Equal(-1882, MarsLayout.Beside(Work, -1900, 100, 420, 200, 500, 18, rightToLeft: true).X);

    /// <summary>While the answer streams in, the box grows: it must not jump from below the pointer to above it.</summary>
    [Fact]
    public void TheSideIsChosenForTheTallestBoxSoItDoesNotJumpWhileItGrows()
    {
        var small = MarsLayout.Beside(Work, -1000, 400, 420, 150, mostHeight: 500, offset: 18, rightToLeft: false);
        var grown = MarsLayout.Beside(Work, -1000, 400, 420, 500, mostHeight: 500, offset: 18, rightToLeft: false);

        Assert.Equal(400 - 18, small.Y + small.Height);   // above the pointer from the start
        Assert.Equal(400 - 18, grown.Y + grown.Height);
    }

    [Fact]
    public void ABoxLargerThanTheScreenStartsAtItsCorner() =>
        Assert.Equal(new Int32Rect(-1920, -200, 1920, 1040), MarsLayout.Beside(Work, -1000, 100, 3000, 2000, 2000, 18, false));

    [Fact]
    public void TheFirstActionIsAtTheTopAndTheRestGoClockwise()
    {
        var top = MarsLayout.ItemCenter(0, 8, 100);
        var right = MarsLayout.ItemCenter(2, 8, 100);

        Assert.Equal((0, -100), (Math.Round(top.X, 6), Math.Round(top.Y, 6)));
        Assert.Equal((100, 0), (Math.Round(right.X, 6), Math.Round(right.Y, 6)));
    }

    [Fact]
    public void OnlyHttpsLinksAreOfferedEachOnceAndAtMostThree()
    {
        var answer = "See (https://example.com/a), http://example.com/plain and \"https://example.com/b\". Again https://example.com/a. " +
            "Then <https://example.org/c?x=1> and https://example.net/d.";

        Assert.Equal(["https://example.com/a", "https://example.com/b", "https://example.org/c?x=1"], Mars.Links(answer));
        Assert.Empty(Mars.Links("no link, only https:// on its own"));
    }
}
