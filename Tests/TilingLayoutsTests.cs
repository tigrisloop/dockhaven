using System.Windows;
using Dockhaven.Services.Tiling;

namespace Dockhaven.Tests;

public sealed class TilingLayoutsTests
{
    [Theory]
    [InlineData("Bsp")]
    [InlineData("Columns")]
    [InlineData("Rows")]
    [InlineData("Monocle")]
    public void EmptyAndSingleWindow(string kind)
    {
        var work = new Int32Rect(-1920, -31, 1920, 1041);
        var layout = Layout(kind);

        Assert.Empty(layout.Arrange(work, gap: 8));
        Assert.Empty(layout.Add(1).Arrange(Int32Rect.Empty));
        Assert.Equal((1, new Int32Rect(-1912, -23, 1904, 1025)),
            Assert.Single(layout.Add(1).Arrange(work, gap: 8)));
    }

    [Theory]
    [InlineData("Bsp")]
    [InlineData("Columns")]
    [InlineData("Rows")]
    [InlineData("Monocle")]
    public void EveryLayoutUsesTheDisplayPixelsAndScalesTheGapOnce(string kind)
    {
        var layout = Layout(kind, 4);
        var landscape = layout.Arrange(new(-1921, 0, 1921, 1080), gap: 7, dpi: 96);
        var portrait = layout.Arrange(new(0, -211, 1080, 1919), gap: 7, dpi: 144);

        AssertFootprint(landscape, new(-1914, 7, 1907, 1066));
        AssertFootprint(portrait, new(11, -200, 1058, 1897));
        Assert.Equal(4, landscape.Count);
        Assert.Equal(4, portrait.Count);

        switch (kind)
        {
            case "Bsp":
                Assert.Equal(new(-1914, 7, 950, 530), landscape[0].Bounds);
                Assert.Equal(new(11, -200, 524, 943), portrait[0].Bounds);
                Assert.Equal(new(546, -200, 523, 943), portrait[1].Bounds);
                break;
            case "Columns":
                Assert.All(portrait, tile => Assert.Equal((-200, 1897), (tile.Bounds.Y, tile.Bounds.Height)));
                for (int i = 1; i < portrait.Count; i++)
                    Assert.Equal(11, portrait[i].Bounds.X - (portrait[i - 1].Bounds.X + portrait[i - 1].Bounds.Width));
                break;
            case "Rows":
                Assert.All(portrait, tile => Assert.Equal((11, 1058), (tile.Bounds.X, tile.Bounds.Width)));
                for (int i = 1; i < portrait.Count; i++)
                    Assert.Equal(11, portrait[i].Bounds.Y - (portrait[i - 1].Bounds.Y + portrait[i - 1].Bounds.Height));
                break;
            case "Monocle":
                Assert.All(portrait, tile => Assert.Equal(new(11, -200, 1058, 1897), tile.Bounds));
                Assert.All(landscape, tile => Assert.Equal(new(-1914, 7, 1907, 1066), tile.Bounds));
                break;
        }
    }

    [Theory]
    [InlineData("Bsp")]
    [InlineData("Columns")]
    [InlineData("Rows")]
    public void OddPixelsAreCoveredExactlyWithNoGap(string kind)
    {
        var work = new Int32Rect(-131, -19, 103, 57);
        var tiles = Layout(kind, 17).Arrange(work);

        Assert.Equal(17, tiles.Count);
        AssertPartition(tiles, work);
    }

    [Theory]
    [InlineData("Bsp", 2, 2, 4)]
    [InlineData("Bsp", 1, 5, 5)]
    [InlineData("Columns", 3, 21, 3)]
    [InlineData("Rows", 21, 3, 3)]
    public void MoreWindowsThanFitLeavePositiveNonOverlappingTiles(string kind, int width, int height, int placed)
    {
        var layout = Layout(kind, 9);
        var work = new Int32Rect(-29, 3, width, height);
        var tiles = layout.Arrange(work, int.MaxValue, uint.MaxValue);

        Assert.Equal(placed, tiles.Count);
        Assert.Equal(9, layout.Windows.Count());
        AssertPartition(tiles, work);
        Assert.Equal(9, layout.Arrange(new(0, 0, 1000, 1000)).Count);
    }

    [Theory]
    [InlineData("Bsp")]
    [InlineData("Rows")]
    [InlineData("Columns")]
    [InlineData("Monocle")]
    public void OversizedGapsShrinkBeforeDroppingAnyWindowThatFits(string kind)
    {
        var work = new Int32Rect(20, -50, 12, 7);
        var layout = Layout(kind, 4);
        var tiles = layout.Arrange(work, int.MaxValue);

        Assert.Equal(4, tiles.Count);
        int gap = kind switch { "Rows" => 0, "Monocle" => 3, _ => 1 };
        AssertFootprint(tiles, new(work.X + gap, work.Y + gap, work.Width - 2 * gap, work.Height - 2 * gap));
        Assert.Equal(layout.Arrange(work), layout.Arrange(work, gap: -5));
    }

    private static readonly Int32Rect Square = new(0, 0, 100, 100);

    [Theory]
    [InlineData(0, "Left", -1)]
    [InlineData(0, "Right", 2)]
    [InlineData(0, "Up", -1)]
    [InlineData(0, "Down", 1)]
    [InlineData(1, "Left", -1)]
    [InlineData(1, "Right", 3)]
    [InlineData(1, "Up", 0)]
    [InlineData(1, "Down", -1)]
    [InlineData(2, "Left", 0)]
    [InlineData(2, "Right", -1)]
    [InlineData(2, "Up", -1)]
    [InlineData(2, "Down", 3)]
    [InlineData(3, "Left", 1)]
    [InlineData(3, "Right", -1)]
    [InlineData(3, "Up", 2)]
    [InlineData(3, "Down", -1)]
    public void FocusAndSwapInEveryDirectionAtEveryEdge(int from, string arrow, int to)
    {
        var layout = Layout("Bsp", 4);
        var tiles = layout.Arrange(Square, gap: 3);
        var direction = Enum.Parse<TilingDirection>(arrow);
        nint source = tiles[from].Window;

        Assert.Equal(to < 0 ? 0 : tiles[to].Window, layout.Focus(source, direction, Square, gap: 3));
        var swapped = layout.Swap(source, direction, Square, gap: 3);
        if (to < 0)
        {
            Assert.Same(layout, swapped);
            return;
        }

        var result = swapped.Arrange(Square, gap: 3);
        for (int i = 0; i < tiles.Count; i++)
        {
            int oldWindow = i == from ? to : i == to ? from : i;
            Assert.Equal((tiles[oldWindow].Window, tiles[i].Bounds), result[i]);
        }
        Assert.Equal(tiles, layout.Arrange(Square, gap: 3));
    }

    [Fact]
    public void FocusPrefersASharedEdgeAndBreaksTiesByLayoutOrder()
    {
        var layout = Layout("Bsp", 3);
        var tiles = layout.Arrange(Square);

        Assert.Equal(tiles[0].Window, layout.Focus(tiles[2].Window, TilingDirection.Left, Square));
        Assert.Equal(tiles[2].Window, layout.Focus(tiles[1].Window, TilingDirection.Right, Square));
        Assert.Equal(0, layout.Focus(99, TilingDirection.Right, Square));
    }

    [Theory]
    [InlineData("Columns", "Right", "Left", "Down", true)]
    [InlineData("Rows", "Down", "Up", "Right", false)]
    [InlineData("Bsp", "Right", "Left", "Down", true)]
    public void ResizeGrowsAndShrinksTheSharedSplitWithinItsLimits(string kind, string forward, string back, string cross, bool across)
    {
        var layout = Layout(kind, 2);
        var grow = Enum.Parse<TilingDirection>(forward);
        var reverse = Enum.Parse<TilingDirection>(back);
        var sideways = Enum.Parse<TilingDirection>(cross);

        Assert.Equal(2, layout.Focus(1, grow, Square));
        Assert.Equal(1, layout.Focus(2, reverse, Square));
        Assert.Equal(0, layout.Focus(1, sideways, Square));
        Assert.Same(layout, layout.Resize(1, reverse, 0.2, Square));
        Assert.Same(layout, layout.Resize(1, sideways, 0.2, Square));
        Assert.Same(layout, layout.Resize(1, grow, double.NaN, Square));
        Assert.Same(layout, layout.Resize(1, grow, double.PositiveInfinity, Square));

        var maximum = layout.Resize(1, grow, 2, Square);
        var minimum = maximum.Resize(1, grow, -2, Square);
        var fromOtherSide = layout.Resize(2, reverse, 0.2, Square);

        Assert.Equal(90, Extent(maximum));
        Assert.Equal(10, Extent(minimum));
        Assert.Equal(30, Extent(fromOtherSide));
        Assert.Equal(50, Extent(layout));
        AssertPartition(maximum.Arrange(Square), Square);
        AssertPartition(minimum.Arrange(Square), Square);

        int Extent(TilingLayouts state)
        {
            var first = state.Arrange(Square)[0].Bounds;
            return across ? first.Width : first.Height;
        }
    }

    [Fact]
    public void ResizingAfterRemovalKeepsTheRequestedDirection()
    {
        var work = new Int32Rect(0, 0, 1000, 1000);
        var layout = Layout("Columns", 17).Resize(16, TilingDirection.Right, -0.01, work);
        for (nint window = 1; window <= 8; window++)
            layout = layout.Remove(window);

        Assert.Equal(17, layout.Focus(16, TilingDirection.Right, work));
        Assert.Same(layout, layout.Resize(16, TilingDirection.Right, 0.01, work));
    }

    [Fact]
    public void BspResizesTheSplitOnTheRequestedSide()
    {
        var layout = Layout("Bsp", 4);
        var tiles = layout.Arrange(Square, gap: 4);
        nint topLeft = tiles[0].Window;

        var down = layout.Resize(topLeft, TilingDirection.Down, 0.25, Square, gap: 4).Arrange(Square, gap: 4);
        var right = layout.Resize(topLeft, TilingDirection.Right, 0.25, Square, gap: 4).Arrange(Square, gap: 4);

        Assert.Equal(new(4, 4, 44, 66), down[0].Bounds);
        Assert.Equal(tiles[2], down[2]);
        Assert.Equal(tiles[3], down[3]);
        Assert.Equal(new(4, 4, 66, 44), right[0].Bounds);
        Assert.Equal(new(74, 4, 22, 44), right[2].Bounds);
    }

    [Fact]
    public void AddingBesideAWindowSplitsItsTileAndRemovingPromotesTheSibling()
    {
        var layout = Layout("Bsp", 2);
        var original = layout.Arrange(Square);
        var added = layout.Add(3, beside: 1);
        var tiles = added.Arrange(Square);

        Assert.Equal([(1, new Int32Rect(0, 0, 50, 50)), (3, new Int32Rect(0, 50, 50, 50)), original[1]], tiles);
        Assert.Equal(original, added.Remove(3).Arrange(Square));
        Assert.Equal([(3, original[0].Bounds), original[1]], added.Remove(1).Arrange(Square));
        Assert.Same(added, added.Add(3));
        Assert.Same(added, added.Add(0));
        Assert.Same(added, added.Remove(99));
        Assert.Equal(original, layout.Arrange(Square));
    }

    [Fact]
    public void AWindowRemainsFloatingUntilRetiledOrRemoved()
    {
        var layout = Layout("Columns", 2);
        var floating = layout.Float(1);

        Assert.True(floating.IsFloating(1));
        Assert.False(layout.IsFloating(1));
        Assert.Equal((2, Square), Assert.Single(floating.Arrange(Square)));
        Assert.Same(floating, floating.Add(1));
        Assert.Same(floating, floating.Float(1));
        Assert.Equal(0, floating.Focus(1, TilingDirection.Left, Square));
        Assert.Equal([2, 1], floating.Retile(1).Arrange(Square).Select(tile => tile.Window));
        Assert.False(floating.Retile(1).IsFloating(1));
        Assert.False(floating.Remove(1).IsFloating(1));
        Assert.Equal(2, floating.Remove(1).Add(1).Arrange(Square).Count);
    }

    [Fact]
    public void MonocleHasNoDirectionalNeighbourOrSplitToResize()
    {
        var layout = Layout("Monocle", 3);
        foreach (var direction in Enum.GetValues<TilingDirection>())
        {
            Assert.Equal(0, layout.Focus(1, direction, Square));
            Assert.Same(layout, layout.Swap(1, direction, Square));
            Assert.Same(layout, layout.Resize(1, direction, 0.2, Square));
        }
    }

    private static TilingLayouts Layout(string kind, int count = 0)
    {
        var layout = new TilingLayouts(Enum.Parse<TilingLayout>(kind));
        for (int window = 1; window <= count; window++)
            layout = layout.Add(window);
        return layout;
    }

    private static bool Inside(Int32Rect rect, Int32Rect work) =>
        rect.X >= work.X && rect.Y >= work.Y && rect.X + rect.Width <= work.X + work.Width
        && rect.Y + rect.Height <= work.Y + work.Height;

    private static void AssertFootprint(IReadOnlyList<(nint Window, Int32Rect Bounds)> tiles, Int32Rect area)
    {
        Assert.Equal(tiles.Count, tiles.Select(tile => tile.Window).Distinct().Count());
        Assert.All(tiles, tile =>
        {
            Assert.True(tile.Bounds.Width > 0 && tile.Bounds.Height > 0);
            Assert.True(Inside(tile.Bounds, area));
        });
        Assert.Equal(area.X, tiles.Min(tile => tile.Bounds.X));
        Assert.Equal(area.Y, tiles.Min(tile => tile.Bounds.Y));
        Assert.Equal(area.X + area.Width, tiles.Max(tile => tile.Bounds.X + tile.Bounds.Width));
        Assert.Equal(area.Y + area.Height, tiles.Max(tile => tile.Bounds.Y + tile.Bounds.Height));
    }

    private static void AssertPartition(IReadOnlyList<(nint Window, Int32Rect Bounds)> tiles, Int32Rect area)
    {
        AssertFootprint(tiles, area);
        Assert.Equal(area.Width * area.Height, tiles.Sum(tile => tile.Bounds.Width * tile.Bounds.Height));
        for (int i = 0; i < tiles.Count; i++)
        for (int j = i + 1; j < tiles.Count; j++)
        {
            var a = tiles[i].Bounds;
            var b = tiles[j].Bounds;
            Assert.True(a.X + a.Width <= b.X || b.X + b.Width <= a.X ||
                a.Y + a.Height <= b.Y || b.Y + b.Height <= a.Y);
        }
    }
}
