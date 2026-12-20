namespace Dockhaven.Tests;

public class AltTabOrderTests
{
    private static AltTabSwitcher.WindowFacts App(nint handle) =>
        new(handle, true, 0, false, false, "App", "Window", 800, 600, false, 0);

    [Theory]
    [InlineData(3840, 1080)]
    [InlineData(450, 1600)]
    [InlineData(1920, 1080)]
    public void CardFitsWithoutStretchingCapturedFrame(int width, int height)
    {
        var size = FlipOverlay.CardSize(width, height);
        Assert.InRange(size.Width, 0, 1.85);
        Assert.InRange(size.Height, 0, 1);
        Assert.Equal((double)width / height, size.Width / size.Height, 8);
        Assert.True(size.Width == 1.85 || size.Height == 1);
    }

    [Fact]
    public void ForegroundTakesPrecedenceOverItsRootAndRecentHistory()
    {
        var windows = new[] { App(1), App(2) with { ExStyle = 0x40000, RootOwner = 1 }, App(3) };

        var ordered = AltTabSwitcher.Order(windows, 2, 1, handle => handle, _ => true, [3, 2, 1]);

        Assert.Equal(new nint[] { 2, 3, 1 }, ordered.Select(window => window.Handle));
    }

    [Fact]
    public void MissingAndRepeatedRecentHandlesDoNotAddOrDropWindows()
    {
        var windows = new[] { App(1), App(2), App(3), App(4) };

        var ordered = AltTabSwitcher.Order(windows, 0, 0, handle => handle, _ => true, [3, 99, 3, 2]);

        Assert.Equal(new nint[] { 3, 2, 1, 4 }, ordered.Select(window => window.Handle));
    }

    [Fact]
    public void HiddenOwnerPopupCycleIsBounded()
    {
        var steps = 0;
        var owned = App(3) with { RootOwner = 1 };

        bool shown = AltTabSwitcher.Shows(owned, handle =>
        {
            steps++;
            return handle == 1 ? 2 : 1;
        }, _ => false);

        Assert.False(shown);
        Assert.Equal(32, steps);
    }
}
