using System.Windows;
using System.Windows.Media.Media3D;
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

    private static readonly Rect Screen = new(0, 0, 1920, 1080);
    private static readonly Rect Normal = new(500, 300, 800, 500), Maximized = new(0, 0, 1920, 1080);
    private static readonly double[] Along = [0, 1.0 / 24, 1.0 / 8, 1.0 / 6 - 1e-7, 1.0 / 6, 0.3, 0.5, 0.7, 0.875, 1];

    private static Rect Dock(WindowEffects.Side side) => side switch
    {
        WindowEffects.Side.Top => new(900, 4, 48, 48),
        WindowEffects.Side.Left => new(4, 500, 48, 48),
        WindowEffects.Side.Right => new(1868, 500, 48, 48),
        _ => new(900, 1028, 48, 48)
    };

    // Every style, on every edge, for an ordinary and a maximized window (which overlaps the tile), over a grid of picture points.
    private static void ForAll(Action<string, WindowEffects.Side, Rect, Rect, double, double> check)
    {
        foreach (var style in WindowEffects.All)
            foreach (var side in Enum.GetValues<WindowEffects.Side>())
                foreach (var window in new[] { Normal, Maximized })
                    foreach (var u in Along)
                        foreach (var v in Along)
                            check(style, side, window, Dock(side), u, v);
    }

    [Fact]
    public void ThereAreTwentyStylesAndEachNameIsKept()
    {
        Assert.Equal(20, WindowEffects.All.Distinct().Count());
        Assert.Equal(20, WindowEffects.All.Length);
        Assert.All(WindowEffects.All, style => Assert.Equal(style, WindowEffects.Clean(style)));
    }

    [Fact]
    public void EveryStyleStartsAsTheWindowItself() => ForAll((style, side, window, tile, u, v) =>
    {
        var at = WindowEffects.PointAt(style, 0, window, tile, u, v, side);
        Assert.True(Math.Abs(at.X - window.Left - window.Width * u) < 0.01 && Math.Abs(at.Y - window.Top - window.Height * v) < 0.01, $"{style} {side} ({u},{v}) starts at {at}");
        Assert.Equal(1, WindowEffects.OpacityAt(style, 0), 6);
    });

    [Fact]
    public void EveryStyleEndsInTheTileOrInvisible() => ForAll((style, side, window, tile, u, v) =>
    {
        // Fade and Slide never travel to the tile: they end by disappearing.
        if (style is WindowEffects.Fade or WindowEffects.Slide)
        {
            Assert.Equal(0, WindowEffects.OpacityAt(style, 1), 6);
            return;
        }
        var at = WindowEffects.PointAt(style, 1, window, tile, u, v, side);
        Assert.True(at.X >= tile.Left - 1 && at.X <= tile.Right + 1 && at.Y >= tile.Top - 1 && at.Y <= tile.Bottom + 1, $"{style} {side} ({u},{v}) ends at {at}");
        Assert.True(WindowEffects.OpacityAt(style, 1) <= 0.2, style);
    });

    [Fact]
    public void EveryStyleMovesWithoutJumpsOrNaNAndStaysNearTheScreen()
    {
        foreach (var style in WindowEffects.All)
            foreach (var side in Enum.GetValues<WindowEffects.Side>())
                foreach (var (u, v) in new[] { (0.0, 0.0), (1.0, 0.0), (0.0, 1.0), (1.0, 1.0), (0.3, 0.7), (0.5, 0.5) })
                {
                    var last = WindowEffects.PointAt(style, 0, Normal, Dock(side), u, v, side);
                    for (var i = 1; i <= 1000; i++)
                    {
                        var at = WindowEffects.PointAt(style, i / 1000.0, Normal, Dock(side), u, v, side);
                        Assert.True(double.IsFinite(at.X) && double.IsFinite(at.Y) && double.IsFinite(at.Z), $"{style} {side}");
                        Assert.True(at.X > Screen.Left - 300 && at.X < Screen.Right + 300 && at.Y > Screen.Top - 300 && at.Y < Screen.Bottom + 300, $"{style} {side} ({u},{v}) goes to {at}");
                        Assert.InRange(at.Z, -5, 5);    // the overlay's camera cuts off what is farther
                        Assert.True((at - last).Length < 30, $"{style} {side} ({u},{v}) jumps at {i}: {last} to {at}");
                        last = at;
                    }
                }
    }

    [Fact]
    public void AtLeastHalfThePictureIsAlwaysOnTheScreen()
    {
        var bad = new List<string>();
        foreach (var style in WindowEffects.All)
            foreach (var side in Enum.GetValues<WindowEffects.Side>())
                foreach (var window in new[] { Normal, Maximized })
                {
                    var (worst, when) = (1.0, 0.0);
                    for (var i = 0; i <= 100; i++)
                    {
                        var on = 0;
                        for (var u = 0; u < 20; u++)
                            for (var v = 0; v < 20; v++)
                            {
                                var at = WindowEffects.PointAt(style, i / 100.0, window, Dock(side), (u + 0.5) / 20, (v + 0.5) / 20, side);
                                if (Screen.Contains(at.X, at.Y)) on++;
                            }
                        if (on / 400.0 < worst) (worst, when) = (on / 400.0, i / 100.0);
                    }
                    if (worst < 0.5) bad.Add($"{style} {side} {(window == Normal ? "normal" : "maximized")}: {worst:P0} at {when}");
                }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void ShutterStartsWithTheStripNearestASideDock()
    {
        // Otherwise the far strip would have to pass through all the others.
        double Travel(WindowEffects.Side side, double u) => Math.Abs(WindowEffects.PointAt(WindowEffects.Shutter, 0.5, Normal, Dock(side), u, 0.5, side).X - Normal.Left - Normal.Width * u);
        Assert.True(Travel(WindowEffects.Side.Left, 0.05) > Travel(WindowEffects.Side.Left, 0.95));
        Assert.True(Travel(WindowEffects.Side.Right, 0.95) > Travel(WindowEffects.Side.Right, 0.05));
    }

    [Fact]
    public void NoTwoStylesLookTheSame()
    {
        foreach (var side in Enum.GetValues<WindowEffects.Side>())
        {
            var shapes = WindowEffects.All.Select(style => (style, points: new[] { 0.25, 0.5, 0.75 }.SelectMany(p =>
                Along.SelectMany(u => Along.Select(v => WindowEffects.PointAt(style, p, Normal, Dock(side), u, v, side)))).ToArray())).ToArray();
            for (var i = 0; i < shapes.Length; i++)
                for (var j = i + 1; j < shapes.Length; j++)
                    Assert.True(shapes[i].points.Zip(shapes[j].points, (a, b) => new Vector(a.X - b.X, a.Y - b.Y).Length).Average() > 10,
                        $"{shapes[i].style} and {shapes[j].style} on {side}");
        }
    }

    [Fact]
    public void EveryMeshCoversTheWholePictureAtTheStart() => Sta.Run(() =>
    {
        foreach (var style in WindowEffects.All)
        {
            var mesh = GenieAnimator.NewMesh(style);
            var points = GenieAnimator.ShapeAt(style, 0, Normal, Dock(WindowEffects.Side.Bottom), WindowEffects.Side.Bottom);
            Assert.Equal(mesh.TextureCoordinates.Count, points.Count);
            var area = 0.0;
            for (var i = 0; i < mesh.TriangleIndices.Count; i += 3)
            {
                Point3D a = points[mesh.TriangleIndices[i]], b = points[mesh.TriangleIndices[i + 1]], c = points[mesh.TriangleIndices[i + 2]];
                var signed = ((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X)) / 2;
                Assert.True(signed >= -1e-6, style);    // all face the camera
                area += signed;
            }
            Assert.InRange(area, Normal.Width * Normal.Height - 1, Normal.Width * Normal.Height + 1);
            // The later styles cost no more than the sheet the first six are drawn with.
            Assert.True(points.Count <= 97 * 25, style);
        }
    });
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

public class WindowEffectSettingsTests
{
    [Fact]
    public void LoadingAndSavingSettingsHandsStyleAndSpeedToTheAnimator()
    {
        try
        {
            GenieAnimator.Use(new Dockhaven.Models.DockSettings { OpenAnimation = WindowEffects.Swirl, CloseAnimationStyle = "no such style", GenieMilliseconds = 300 });
            Assert.Equal((WindowEffects.Swirl, WindowEffects.Genie, 300), (GenieAnimator.OpenStyle, GenieAnimator.CloseStyle, GenieAnimator.DurationMilliseconds));
        }
        finally { GenieAnimator.Use(new Dockhaven.Models.DockSettings()); }
    }
}
