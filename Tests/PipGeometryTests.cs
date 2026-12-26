using System.Windows;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class PipGeometryTests
{
    // Screen pixels: a 1080p primary at 100 %, a portrait display on its right, a 1440p display at 150 % on its left.
    public static readonly TheoryData<int, int, int, int, double> Displays = new()
    {
        { 0, 0, 1920, 1032, 1.0 },
        { 1920, -420, 1080, 1872, 1.0 },
        { -2560, 0, 2560, 1368, 1.5 }
    };

    [Theory, MemberData(nameof(Displays))]
    public void EveryCornerStaysOnItsOwnDisplayWithItsOwnScalesMargin(int x, int y, int width, int height, double scale)
    {
        var work = new Int32Rect(x, y, width, height);
        var (w, h) = PipGeometry.Size(1600, 900, work, scale);
        var margin = (int)Math.Round(16 * scale);

        Assert.Equal((int)Math.Round(360 * scale), w);
        Assert.Equal(16.0 / 9, (double)w / h, 0.02);
        foreach (var corner in Enum.GetValues<PipCorner>())
        {
            var place = PipGeometry.Place(work, corner, w, h, scale);
            var left = corner is PipCorner.TopLeft or PipCorner.BottomLeft;
            var top = corner is PipCorner.TopLeft or PipCorner.TopRight;
            Assert.Equal(left ? x + margin : x + width - margin - w, place.X);
            Assert.Equal(top ? y + margin : y + height - margin - h, place.Y);
        }
    }

    [Theory, MemberData(nameof(Displays))]
    public void AfterADisplayChangeItIsInItsCornerUnlessThePersonDraggedIt(int x, int y, int width, int height, double scale)
    {
        var work = new Int32Rect(x, y, width, height);
        var old = new Int32Rect(x + 50, y + 60, 200, 120);

        Assert.Equal(PipGeometry.Place(work, PipCorner.TopRight, 360, 203, scale),
            PipGeometry.After(old, work, PipCorner.TopRight, 360, 203, scale, dragged: false));
        Assert.Equal(new Int32Rect(x + 50, y + 60, 360, 203), PipGeometry.After(old, work, PipCorner.TopRight, 360, 203, scale, dragged: true));

        // Out past each edge: brought back to that edge, no further.
        var out1 = new Int32Rect(x - 500, y - 500, 360, 203);
        var out2 = new Int32Rect(x + width + 500, y + height + 500, 360, 203);
        Assert.Equal(new Int32Rect(x, y, 360, 203), PipGeometry.After(out1, work, PipCorner.TopRight, 360, 203, scale, dragged: true));
        Assert.Equal(new Int32Rect(x + width - 360, y + height - 203, 360, 203), PipGeometry.After(out2, work, PipCorner.TopRight, 360, 203, scale, dragged: true));
    }

    [Fact]
    public void ATallPictureFitsTheHeightAndAThinStripKeepsAWindowOneCanClick()
    {
        var work = new Int32Rect(0, 0, 1920, 1032);
        var tall = PipGeometry.Size(500, 2000, work, 1);
        Assert.Equal((160, 270), tall);
        var strip = PipGeometry.Size(2000, 40, work, 1);
        Assert.Equal((360, 90), strip);
    }

    [Fact]
    public void TheWindowIsNeverMoreThanHalfOfASmallDisplay()
    {
        var (w, h) = PipGeometry.Size(1600, 900, new Int32Rect(0, 0, 500, 300), 2);
        Assert.True(w <= 250 && h <= 150, $"{w}x{h}");
    }

    [Fact]
    public void ThePictureIsCentredInItsWindow()
    {
        Assert.Equal(new Int32Rect(0, 41, 360, 7), PipGeometry.Fit(2000, 40, 360, 90));
        Assert.Equal(new Int32Rect(100, 0, 100, 100), PipGeometry.Fit(50, 50, 300, 100));
        Assert.Equal(new Int32Rect(0, 0, 320, 180), PipGeometry.Fit(1600, 900, 320, 180));
    }

    [Fact]
    public void AnAreaIsKeptAsAShareOfTheWindowSoItFollowsMovingAndScaling()
    {
        // The window: invisible borders of 8 pixels left, right and below, on the display left of the primary.
        var bounds = new Int32Rect(-2000, 100, 1016, 608);
        var visible = new Int32Rect(-1992, 100, 1000, 600);

        var share = PipGeometry.Share(new Int32Rect(-1492, 400, 250, 300), bounds, visible)!.Value;

        Assert.Equal(new Rect(508 / 1016.0, 300 / 608.0, 250 / 1016.0, 300 / 608.0), share);
        // Windows counts the thumbnail's source from the window's rectangle, but gives the size of its visible frame only.
        Assert.Equal(new Int32Rect(508, 300, 250, 300), PipGeometry.Source(share, bounds, visible, pictureWidth: 1000));
        // A program that Windows stretches draws a smaller picture than it covers on the screen.
        Assert.Equal(new Int32Rect(254, 150, 125, 150), PipGeometry.Source(share, bounds, visible, pictureWidth: 500));
    }

    [Fact]
    public void OnlyTheVisiblePartOfTheWindowCanBeChosen()
    {
        var bounds = new Int32Rect(0, 0, 1016, 608);
        var visible = new Int32Rect(8, 0, 1000, 600);

        Assert.Equal(new Rect(8 / 1016.0, 0, 92 / 1016.0, 50 / 608.0), PipGeometry.Share(new Int32Rect(-50, -50, 150, 100), bounds, visible));
        Assert.Null(PipGeometry.Share(new Int32Rect(2000, 0, 100, 100), bounds, visible)); // beside the window
        Assert.Null(PipGeometry.Share(new Int32Rect(1000, 0, 100, 100), bounds, visible)); // only 8 pixels of it
        Assert.Null(PipGeometry.Share(new Int32Rect(0, 0, 100, 100), Int32Rect.Empty, visible));
    }

    [Fact]
    public void TheSourceRectangleIsNeverEmpty() =>
        Assert.Equal(new Int32Rect(99, 99, 1, 1),
            PipGeometry.Source(new Rect(0.999, 0.999, 0.0001, 0.0001), new Int32Rect(0, 0, 100, 100), new Int32Rect(0, 0, 100, 100), 100));

    [Fact]
    public void ANewSizeKeepsTheEdgesNextToTheDisplaysBorder()
    {
        var work = new Int32Rect(1920, -420, 1080, 1872);
        // Stands bottom right: it grows to the left and upwards.
        Assert.Equal(new Int32Rect(2624, 1236, 360, 200), PipGeometry.Resize(new Int32Rect(2784, 1336, 200, 100), work, 360, 200));
        // Stands top left: it grows to the right and downwards.
        Assert.Equal(new Int32Rect(1936, -404, 360, 200), PipGeometry.Resize(new Int32Rect(1936, -404, 200, 100), work, 360, 200));
    }

    [Fact]
    public void EachNewWindowTakesAFreeCorner()
    {
        Assert.Equal(PipCorner.BottomRight, PipGeometry.NextCorner([]));
        Assert.Equal(PipCorner.TopRight, PipGeometry.NextCorner([PipCorner.BottomRight]));
        Assert.Equal(PipCorner.BottomRight, PipGeometry.NextCorner([PipCorner.TopRight]));
        Assert.Equal(PipCorner.BottomRight, PipGeometry.NextCorner(Enum.GetValues<PipCorner>()));
    }
}
