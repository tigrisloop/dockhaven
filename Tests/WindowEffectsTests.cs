using System.Windows;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class WindowEffectsTests
{
    private static readonly Rect Window = new(200, 100, 800, 500), Tile = new(560, 900, 60, 60);

    [Theory]
    [InlineData("zoom", "zoom")]
    [InlineData("FADE", "fade")]
    [InlineData(" ripple ", "ripple")]
    [InlineData("nonsense", "genie")]
    [InlineData(null, "genie")]
    public void UnknownNamesFallBackToGenie(string? name, string expected) => Assert.Equal(expected, WindowEffects.Clean(name));

    [Fact]
    public void EveryStyleStartsAsTheWindowAndEndsAtTheTile()
    {
        foreach (var style in WindowEffects.All.Where(style => style != WindowEffects.Genie))
        {
            var start = WindowEffects.PointAt(style, 0, Window, Tile, 0.5, 0.5);
            Assert.Equal(Window.Left + Window.Width / 2, start.X, 3);
            Assert.Equal(Window.Top + Window.Height / 2, start.Y, 3);
            Assert.Equal(1, WindowEffects.OpacityAt(style, 0), 3);
            Assert.True(WindowEffects.OpacityAt(style, 1) <= 0.2, style);
        }
        foreach (var style in new[] { WindowEffects.Zoom, WindowEffects.Flip, WindowEffects.Ripple })
        {
            var end = WindowEffects.PointAt(style, 1, Window, Tile, 0.5, 0.5);
            Assert.InRange(end.X, Tile.Left - 1, Tile.Right + 1);
            Assert.InRange(end.Y, Tile.Top - 1, Tile.Bottom + 1);
        }
    }

    [Fact]
    public void NoStylePutsAPointOffTheScreenOrIntoNaN()
    {
        foreach (var style in WindowEffects.All.Where(style => style != WindowEffects.Genie))
            for (var p = 0.0; p <= 1.0001; p += 0.05)
                foreach (var (u, v) in new[] { (0.0, 0.0), (1.0, 1.0), (0.3, 0.7) })
                {
                    var at = WindowEffects.PointAt(style, p, Window, Tile, u, v);
                    Assert.False(double.IsNaN(at.X) || double.IsNaN(at.Y));
                    Assert.InRange(at.X, -100, 1200);
                    Assert.InRange(at.Y, -100, 1100);
                }
    }
}
