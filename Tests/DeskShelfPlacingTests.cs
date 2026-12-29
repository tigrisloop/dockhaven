using System.Windows;
using Dockhaven.DesktopWidgets;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public sealed class DeskShelfPlacingTests
{
    private static readonly ShelfScreen Laptop = new("path:laptop", new Rect(0, 0, 1920, 1040), 1.5, Primary: true);

    private static Shelf At(double x, double y) => new()
    {
        Display = "path:laptop",
        Places = { ["path:laptop"] = new ShelfPlace(x, y, 320, 240) }
    };

    [Fact]
    public void ARolledShelfIsKeptOnScreenByItsOwnHeightNotByItsFullOne()
    {
        var shelf = At(0, 600);
        // Full height 360 px would push it up to 680; rolled up to 52 DIPs (78 px) it stays where it was put.
        Assert.Equal(new Rect(0, 680, 480, 360), DeskShelfStore.Place(shelf, [Laptop])!.Value.Pixels);
        Assert.Equal(new Rect(0, 900, 480, 78), DeskShelfStore.Place(shelf, [Laptop], rolledHeight: 52)!.Value.Pixels);
        Assert.Equal(new ShelfPlace(0, 600, 320, 240), shelf.Places["path:laptop"]);
    }

    [Fact]
    public void ANewShelfTakesTheFirstSpotThatNoShelfCovers()
    {
        var layout = new ShelfLayout();
        var first = DeskShelfStore.FreeSpot(layout, Laptop);
        layout.Shelves.Add(At(first.X, first.Y));
        var second = DeskShelfStore.FreeSpot(layout, Laptop);
        Assert.False(new Rect(first.X, first.Y, first.Width, first.Height).IntersectsWith(new Rect(second.X, second.Y, second.Width, second.Height)));
        // 1920 x 1040 pixels at 150 % are 1280 x 693 DIPs: inside them.
        Assert.InRange(second.X + second.Width, 0, 1280);
        Assert.InRange(second.Y + second.Height, 0, 694);
    }

    [Fact]
    public void AFullScreenStillGivesASpot()
    {
        var layout = new ShelfLayout();
        for (var i = 0; i < 30; i++)
        {
            var spot = DeskShelfStore.FreeSpot(layout, Laptop);
            Assert.InRange(spot.X, 0, 1280);
            layout.Shelves.Add(At(spot.X, spot.Y));
        }
    }

    [Theory]
    [InlineData(DragDropEffects.Copy | DragDropEffects.Link, ShelfDropKind.AskCopy)]
    [InlineData(DragDropEffects.Copy | DragDropEffects.Move, ShelfDropKind.AskMove)]
    [InlineData(DragDropEffects.Link, ShelfDropKind.Nothing)]
    public void AMoveIsOnlyOfferedWhenTheSourceAllowsOne(DragDropEffects allowed, ShelfDropKind expected) =>
        // Same drive: a move, as Explorer would, but a source that offers none (a drag out of a shelf) keeps its file.
        Assert.Equal(expected, DeskShelfRules.Drop([], [@"C:\a\one.txt"], @"C:\b", false, false, allowed).Kind);

    [Fact]
    public void ADraggedCardSnapsToItsNeighbourOrTheGrid()
    {
        var other = new Rect(100, 100, 320, 240);
        Assert.Equal(new Point(100 + 320 + 16, 100), DeskWidgetManager.Snap(new Rect(441, 107, 320, 240), [other], 1));
        Assert.Equal(new Point(900, 700), DeskWidgetManager.Snap(new Rect(901, 699, 320, 240), [other], 1));
    }
}
