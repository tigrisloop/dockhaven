namespace Dockhaven.Tests;

public class AltTabOrderTests
{
    private static AltTabSwitcher.WindowFacts App(nint handle) =>
        new(handle, true, 0, false, false, "App", "Window", 800, 600, false, 0);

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
