using System.Windows;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class AppBarReservationTests
{
    private static readonly Int32Rect Second = new(1920, 0, 2560, 1440);   // a second display to the right of the first

    [Fact]
    public void TheStripHugsOnlyItsOwnDisplaysEdge()
    {
        Assert.Equal((1920, 1440 - 100, 1920 + 2560, 1440), AppBarReservation.Strip(Edge.Bottom, Second, 100));
        Assert.Equal((1920, 0, 1920 + 2560, 100), AppBarReservation.Strip(Edge.Top, Second, 100));
        Assert.Equal((1920, 0, 1920 + 100, 1440), AppBarReservation.Strip(Edge.Left, Second, 100));
        Assert.Equal((1920 + 2560 - 100, 0, 1920 + 2560, 1440), AppBarReservation.Strip(Edge.Right, Second, 100));
    }

    [Fact]
    public void ADepthBeyondTheDisplayIsHeldToTheDisplay() =>
        Assert.Equal((1920, 0, 4480, 1440), AppBarReservation.Strip(Edge.Bottom, Second, 99999));

    [Fact]
    public void WindowsMovingTheStripClearOfAnotherBarKeepsTheDepth()
    {
        // The taskbar of that display took 48 px at the bottom: Windows hands back a strip that ends 48 px higher.
        var asked = AppBarReservation.Strip(Edge.Bottom, Second, 100);
        var queried = (asked.Left, asked.Top - 48, asked.Right, asked.Bottom - 48);
        var settled = AppBarReservation.Settle(Edge.Bottom, queried, 100);
        Assert.Equal(100, settled.Bottom - settled.Top);
        Assert.Equal(1440 - 48, settled.Bottom);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]    // hiding itself: nothing is reserved
    [InlineData(false, false, false)]  // not on screen
    public void OnlyAShownDockThatStaysOutReserves(bool autoHide, bool shown, bool expected) =>
        Assert.Equal(expected, AppBarReservation.ShouldReserve(autoHide, shown));

    [Fact]
    public void TheDockSitsOnItsOwnStripWhateverTheEdge()
    {
        foreach (var edge in new[] { Edge.Bottom, Edge.Top, Edge.Left, Edge.Right }) OnItsOwnStrip(edge);
    }

    private static void OnItsOwnStrip(Edge edge)
    {
        var monitor = new Int32Rect(0, 0, 1920, 1080);
        var strip = AppBarReservation.Strip(edge, monitor, 100);
        var reserved = new Int32Rect(strip.Left, strip.Top, strip.Right - strip.Left, strip.Bottom - strip.Top);
        // After the reservation Windows' work area is the display minus the strip.
        var work = edge switch
        {
            Edge.Top => new Int32Rect(0, 100, 1920, 980),
            Edge.Left => new Int32Rect(100, 0, 1820, 1080),
            Edge.Right => new Int32Rect(0, 0, 1820, 1080),
            _ => new Int32Rect(0, 0, 1920, 980)
        };
        Assert.Equal(monitor, DockWindow.WithStrip(work, edge, reserved));
    }
}
