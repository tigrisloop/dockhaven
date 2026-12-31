using System.Windows;
using Dockhaven.DesktopWidgets;

namespace Dockhaven.Tests;

/// <summary>Where the dashboard puts its cards: screens and items are values, so no real display is asked.</summary>
public sealed class DeskDashboardLayoutTests
{
    private static readonly DashScreen Laptop = new("laptop", new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1040), 1, Primary: true);
    private static readonly DashScreen Sharp = new("sharp", new Rect(1920, 0, 3840, 2160), new Rect(1920, 0, 3840, 2080), 2, Primary: false);
    private static readonly DashScreen Small = new("small", new Rect(-1280, 0, 1280, 720), new Rect(-1280, 0, 1280, 680), 1, Primary: false);

    private static DeskItem At(double x, double y, DeskSize size = DeskSize.Small, double scale = 1) =>
        new() { Kind = "analog", Size = size, X = x, Y = y, PixelPosition = true, Scale = scale };

    private static IReadOnlyList<Rect> Place(int target, DashScreen[] screens, params DeskItem[] items) =>
        DeskDashboardLayout.Place(items, screens, target);

    [Fact]
    public void OnTheWidgetsOwnDisplayTheyStandExactlyWhereTheyAre()
    {
        var places = Place(0, [Laptop], At(32, 96), At(212, 96), At(32, 276, DeskSize.Medium, 1.5));
        Assert.Equal(new Rect(32, 96, 164, 164), places[0]);
        Assert.Equal(new Rect(212, 96, 164, 164), places[1]);
        Assert.Equal(new Rect(32, 276, 344 * 1.5, 164 * 1.5), places[2]);
    }

    [Fact]
    public void AScaledDisplayIsMeasuredInItsOwnUnits()
    {
        var places = Place(1, [Laptop, Sharp], At(1920 + 200, 400));
        Assert.Equal(new Rect(100, 200, 164, 164), places[0]);
    }

    [Fact]
    public void ASmallerDisplayKeepsTheRelativePlacesAndKeepsEverythingInside()
    {
        var places = Place(1, [Laptop, Small], At(0, 0), At(1756, 876), At(960, 0));
        Assert.Equal(new Point(0, 0), places[0].TopLeft);
        Assert.InRange(places[1].Right, 1270, 1280); // cards shrink by the smaller ratio, so this edge ends just inside
        Assert.Equal(680, places[1].Bottom, 3);
        Assert.Equal(960 * 1280d / 1920, places[2].X, 3);
        Assert.All(places, place => Assert.True(place.Width < 164 && place.Width > 100));
    }

    [Fact]
    public void WidgetsOfTwoDisplaysDoNotCoverEachOther()
    {
        // The same place on both displays.
        var places = Place(0, [Laptop, Small], At(32, 96), At(-1280 + 21, 63));
        Assert.Equal(new Rect(32, 96, 164, 164), places[0]);
        var both = Rect.Intersect(places[0], places[1]);
        Assert.True(both.IsEmpty || both.Width * both.Height < 0.001);
        Assert.True(new Rect(0, 0, 1920, 1040).Contains(places[1]));
    }

    [Fact]
    public void AWidgetMovedOutOfTheWayIsNotCoveredByItsOwnNeighbour()
    {
        // The second stands where the first is, so it moves; the third, its own neighbour, stands where it moves to.
        var places = Place(0, [Laptop, Small], At(0, 0), At(-1280, 0), At(-1280 + 180, 0));
        for (var i = 0; i < places.Count; i++)
            for (var j = i + 1; j < places.Count; j++)
            {
                var both = Rect.Intersect(places[i], places[j]);
                Assert.True(both.IsEmpty || both.Width * both.Height < 0.01, $"{i} covers {j}");
            }
    }

    [Fact]
    public void ManyWidgetsFromElsewhereShrinkUntilTheyFit()
    {
        var items = new[] { Laptop, Small }.SelectMany(screen => Enumerable.Range(0, 12)
            .Select(i => At(screen.Work.X + i % 4 * 180, screen.Work.Y + i / 4 * 180))).ToArray();
        var places = Place(1, [Laptop, Small], items);
        Assert.Equal(24, places.Count);
        Assert.All(places, place => Assert.True(new Rect(-0.01, -0.01, 1280.02, 680.02).Contains(place)));
        for (var i = 0; i < places.Count; i++)
            for (var j = i + 1; j < places.Count; j++)
            {
                var both = Rect.Intersect(places[i], places[j]);
                Assert.True(both.IsEmpty || both.Width * both.Height < 0.01, $"{i} covers {j}");
            }
    }

    [Fact]
    public void AWidgetOfADisplayThatIsAwayIsBroughtInside()
    {
        var places = Place(0, [Laptop], At(5000, 3000), At(double.NaN, double.NaN, DeskSize.Small, double.NaN));
        Assert.All(places, place => Assert.True(new Rect(0, 0, 1920, 1040).Contains(place)));
    }

    [Fact]
    public void APositionFromAnOldFileIsReadInScreenUnits()
    {
        var item = At(100, 100);
        item.PixelPosition = false;
        var doubled = Sharp with { Primary = true, Work = new Rect(0, 0, 3840, 2080), Bounds = new Rect(0, 0, 3840, 2160) };
        Assert.Equal(new Point(100, 100), Place(0, [doubled], item)[0].TopLeft);
    }

    [Fact]
    public void TheKeyboardGoesRowByRowAsTheCardsStand()
    {
        Rect[] places = [new(400, 100, 100, 100), new(0, 300, 100, 100), new(0, 110, 100, 100)];
        Assert.Equal([2, 0, 1], DeskDashboardLayout.ReadingOrder(places, rightToLeft: false));
        Assert.Equal([0, 2, 1], DeskDashboardLayout.ReadingOrder(places, rightToLeft: true));
    }
}
