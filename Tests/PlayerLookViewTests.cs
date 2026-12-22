using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

public class PlayerLookViewTests
{
    private static BitmapSource Cover()
    {
        var picture = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
        picture.Freeze();
        return picture;
    }

    public static TheoryData<string> Looks => new(PlayerLooks.All);

    [Theory]
    [MemberData(nameof(Looks))]
    public void EveryLookCanBeBuiltAgainForTheNextSongAndAfterSwitchingLooks(string look) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR"); // a decimal comma must not reach the path texts
        try
        {
            var view = new PlayerLookView(96);
            view.Set(look, Cover(), true, 0.2);
            view.Set(look, Cover(), true, 0.4);   // a new cover: built again
            view.Set(look, null, false, 0.6);
            view.Set(PlayerLooks.Vinyl, Cover(), true);
            view.Set(look, Cover(), true, 1);     // back to it
            view.Set(PlayerLooks.Card, null, false);
            view.Set(look, null, true, double.NaN);
            Assert.Equal(look, view.Look);
            view.Measure(new Size(500, 500));
            view.Arrange(new Rect(view.DesiredSize));
            Assert.Equal((look == PlayerLooks.Cassette ? 144 : 96, 96), (Math.Round(view.ActualWidth), Math.Round(view.ActualHeight)));
            view.Measure(new Size(120, 500)); // the upright desktop widget is narrower than the cassette
            Assert.InRange(view.DesiredSize.Width, 0, 120);
        }
        finally { CultureInfo.CurrentCulture = before; }
    });

    [Theory]
    [MemberData(nameof(Looks))]
    public void MovementStartsAndLeavesNoClockBehind(string look) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var view = new PlayerLookView(96);
        view.Set(look, null, true, 0.5);
        Assert.Equal(0, Clocks(view)); // not on the screen yet: nothing moves
        view.Move(true);
        Assert.Equal(look != PlayerLooks.Card, Clocks(view) > 0);
        var old = view.Children[0];
        view.Move(false);
        Assert.Equal(0, Clocks(view));
        // The next song while it moves: the old drawing must not go on ticking off the screen.
        view.Move(true);
        view.Set(look, Cover(), true, 0);
        Assert.Equal(0, Clocks(old));
    });

    /// <summary>How many animated things (elements, or their transforms) are in the drawing.</summary>
    private static int Clocks(DependencyObject item)
    {
        var count = item is UIElement element ? (element.HasAnimatedProperties ? 1 : 0) + (element.RenderTransform is { HasAnimatedProperties: true } ? 1 : 0) : 0;
        foreach (var child in LogicalTreeHelper.GetChildren(item).OfType<DependencyObject>()) count += Clocks(child);
        return count;
    }

    [Fact]
    public void TheTapeFollowsTheSong() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var view = new PlayerLookView(96);
        view.Set(PlayerLooks.Cassette, null, false, 0);
        double[] Packs() => Shapes(view).Select(p => p.Data).OfType<EllipseGeometry>().Where(g => !g.IsFrozen).Select(g => g.RadiusX).ToArray();
        var start = Packs();
        view.SetProgress(1);
        var end = Packs();
        Assert.Equal(2, start.Length);
        Assert.Equal((start[0], start[1]), (end[1], end[0]));
        Assert.True(start[0] > start[1]);
    });

    private static IEnumerable<Path> Shapes(DependencyObject item) =>
        LogicalTreeHelper.GetChildren(item).OfType<DependencyObject>().SelectMany(child => child is Path path ? [path] : Shapes(child));
}
