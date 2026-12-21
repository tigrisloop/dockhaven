using System.Windows;

namespace Dockhaven.Tests;

/// <summary>The full dock stands on its own appbar strip: the work area Windows reports shrinks by the strip, and the dock must be placed in the area grown back out to the strip's outer side.</summary>
public class FullDockStripTests
{
    [Fact]
    public void TheBottomDockIsPlacedAtTheOuterSideOfItsStripBeforeAndAfterWindowsShrinksTheWorkArea()
    {
        var strip = new Int32Rect(0, 968, 1920, 72);               // 72 px strip above a taskbar-less bottom at 1040
        var before = new Rect(0, 0, 1920, 1040);
        var after = new Rect(0, 0, 1920, 968);                      // Windows took the strip out of the work area
        Assert.Equal(before, MainWindow.ExpandToStrip(before, Edge.Bottom, strip, 1));
        Assert.Equal(before, MainWindow.ExpandToStrip(after, Edge.Bottom, strip, 1));
    }

    [Fact]
    public void TheOtherEdgesGrowBackOutToo()
    {
        Assert.Equal(new Rect(0, 0, 1920, 1080), MainWindow.ExpandToStrip(new Rect(0, 72, 1920, 1008), Edge.Top, new Int32Rect(0, 0, 1920, 72), 1));
        Assert.Equal(new Rect(0, 0, 1920, 1080), MainWindow.ExpandToStrip(new Rect(72, 0, 1848, 1080), Edge.Left, new Int32Rect(0, 0, 72, 1080), 1));
        Assert.Equal(new Rect(0, 0, 1920, 1080), MainWindow.ExpandToStrip(new Rect(0, 0, 1848, 1080), Edge.Right, new Int32Rect(1848, 0, 72, 1080), 1));
    }

    [Fact]
    public void ScaledDisplaysConvertThePixelStripToDeviceIndependentUnits()
    {
        // 150%: 1280 x 720 units of 1920 x 1080 pixels; the strip is 108 px deep = 72 units.
        var strip = new Int32Rect(0, 972, 1920, 108);
        var area = MainWindow.ExpandToStrip(new Rect(0, 0, 1280, 648), Edge.Bottom, strip, 1.5);
        Assert.Equal(720, area.Bottom, 3);
        Assert.Equal(0, area.Top);
    }

    [Fact]
    public void ABadScaleChangesNothing() =>
        Assert.Equal(new Rect(0, 0, 100, 100), MainWindow.ExpandToStrip(new Rect(0, 0, 100, 100), Edge.Bottom, new Int32Rect(0, 90, 100, 10), 0));
}
