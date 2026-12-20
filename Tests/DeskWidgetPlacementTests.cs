using System.Text.Json;
using System.Windows;
using Dockhaven.DesktopWidgets;

namespace Dockhaven.Tests;

public class DeskWidgetPlacementTests
{
    [Fact]
    public void FitClampsToTheSelectedMonitorsWorkingArea()
    {
        var result = DeskWidgetManager.Fit(new Point(-10, 1030), new Size(200, 100),
            new Rect(-1920, 30, 1920, 1010), 1.5);

        Assert.Equal(new Point(-300, 890), result.Position);
        Assert.Equal(1.5, result.Scale);
    }

    [Fact]
    public void FitScalesDownAnOversizedWidgetUntilItsResizeGripIsReachable()
    {
        var result = DeskWidgetManager.Fit(new Point(300, -300), new Size(1000, 800),
            new Rect(0, -600, 800, 560), 2);

        Assert.Equal(new Point(100, -600), result.Position);
        Assert.Equal(0.7, result.Scale);
    }

    [Fact]
    public void ExistingLayoutsRetainTheirPositionsAndDefaultScale()
    {
        var legacy = JsonSerializer.Deserialize<DeskItem>("""{"X":-240,"Y":160}""")!;
        Assert.False(legacy.PixelPosition);
        Assert.Equal(-240, legacy.X);
        Assert.Equal(160, legacy.Y);
        Assert.Equal(1, legacy.Scale);

        legacy.PixelPosition = true;
        legacy.Scale = 1.25;
        var saved = JsonSerializer.Deserialize<DeskItem>(JsonSerializer.Serialize(legacy))!;
        Assert.True(saved.PixelPosition);
        Assert.Equal(-240, saved.X);
        Assert.Equal(160, saved.Y);
        Assert.Equal(1.25, saved.Scale);
    }
}
