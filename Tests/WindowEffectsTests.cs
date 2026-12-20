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

public class GenieSideTests
{
    private static readonly System.Windows.Rect Screen = new(0, 0, 1920, 1080);
    private static readonly System.Windows.Rect Window = new(500, 300, 800, 500);

    private static System.Windows.Rect Tile(WindowEffects.Side side) => side switch
    {
        WindowEffects.Side.Top => new(900, 4, 48, 48),
        WindowEffects.Side.Left => new(4, 500, 48, 48),
        WindowEffects.Side.Right => new(1868, 500, 48, 48),
        _ => new(900, 1028, 48, 48)
    };

    [Fact]
    public void TheEdgeIsTheNearestOneToTheTile()
    {
        foreach (var side in Enum.GetValues<WindowEffects.Side>())
            Assert.Equal(side, WindowEffects.SideOf(Tile(side), Screen));
    }

    [Fact]
    public void BottomIsTheOriginalGenieShape()
    {
        var tile = Tile(WindowEffects.Side.Bottom);
        foreach (var p in new[] { 0.0, 0.2, 0.5, 0.8, 1.0 })
            foreach (var (u, v) in new[] { (0.0, 0.0), (1.0, 0.0), (0.3, 0.6), (1.0, 1.0) })
            {
                // The shape the animator used before the dock could be on another edge.
                static double Smooth(double t) => t * t * (3 - 2 * t);
                var bend = Smooth(Math.Clamp(p / 0.42, 0, 1));
                var bottomT = 1 - Math.Pow(1 - Math.Clamp(p / 0.62, 0, 1), 3);
                var topT = Math.Pow(Math.Clamp((p - 0.16) / 0.84, 0, 1), 3);
                var top = Window.Top + (tile.Top - Window.Top) * topT;
                var bottom = Window.Bottom + (tile.Bottom - Window.Bottom) * bottomT;
                var y = top + (bottom - top) * v;
                var shape = bend * Smooth(Math.Clamp((y - Window.Top) / Math.Max(1, tile.Top - Window.Top), 0, 1));
                var left = Window.Left + (tile.Left - Window.Left) * shape;
                var right = Window.Right + (tile.Right - Window.Right) * shape;
                var expected = new System.Windows.Point(left + (right - left) * u, y);
                var actual = WindowEffects.GeniePoint(p, Window, tile, u, v, WindowEffects.Side.Bottom);
                Assert.Equal(expected.X, actual.X, 6);
                Assert.Equal(expected.Y, actual.Y, 6);
            }
    }

    [Fact]
    public void EveryEdgeStartsAsTheWindowAndEndsAtTheTile()
    {
        foreach (var side in Enum.GetValues<WindowEffects.Side>())
        {
            var tile = Tile(side);
            foreach (var (u, v) in new[] { (0.0, 0.0), (1.0, 0.0), (0.5, 0.5), (0.0, 1.0), (1.0, 1.0) })
            {
                var start = WindowEffects.GeniePoint(0, Window, tile, u, v, side);
                Assert.Equal(Window.Left + Window.Width * u, start.X, 6);
                Assert.Equal(Window.Top + Window.Height * v, start.Y, 6);
                var end = WindowEffects.GeniePoint(1, Window, tile, u, v, side);
                Assert.True(end.X >= tile.Left - 1 && end.X <= tile.Right + 1 && end.Y >= tile.Top - 1 && end.Y <= tile.Bottom + 1, $"{side} ({u},{v}) ends at {end}");
            }
        }
    }

    [Fact]
    public void ThePictureStaysUprightAndTheNearEndLeadsTowardTheDock()
    {
        // Top dock: the window's top edge is nearer the dock, so it leads (moves further up than the bottom edge in the first half).
        var tile = Tile(WindowEffects.Side.Top);
        var top = WindowEffects.GeniePoint(0.4, Window, tile, 0.5, 0, WindowEffects.Side.Top);
        var bottom = WindowEffects.GeniePoint(0.4, Window, tile, 0.5, 1, WindowEffects.Side.Top);
        Assert.True(top.Y < bottom.Y);
        Assert.True(Window.Top - top.Y > Window.Bottom - bottom.Y);
        // Left dock: the left edge leads, and the left edge stays on the left of the right edge.
        var left = WindowEffects.GeniePoint(0.4, Window, Tile(WindowEffects.Side.Left), 0, 0.5, WindowEffects.Side.Left);
        var right = WindowEffects.GeniePoint(0.4, Window, Tile(WindowEffects.Side.Left), 1, 0.5, WindowEffects.Side.Left);
        Assert.True(left.X < right.X);
        Assert.True(Window.Left - left.X > Window.Right - right.X);
    }
}
