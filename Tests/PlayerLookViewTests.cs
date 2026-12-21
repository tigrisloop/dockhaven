using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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

    [Fact]
    public void TheCassetteCanBeBuiltAgainForTheNextSongAndAfterSwitchingLooks() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var view = new PlayerLookView(96);
        view.Set(PlayerLooks.Cassette, Cover(), true, 0.2);
        view.Set(PlayerLooks.Cassette, Cover(), true, 0.4);   // a new cover: built again
        view.Set(PlayerLooks.Cassette, null, false, 0.6);
        view.Set(PlayerLooks.Vinyl, Cover(), true);
        view.Set(PlayerLooks.Cassette, Cover(), true, 1);     // back to the cassette
        view.Set(PlayerLooks.Card, null, false);
        view.Set(PlayerLooks.Cassette, null, true, 0);
        Assert.Equal(PlayerLooks.Cassette, view.Look);
    });

    [Theory]
    [InlineData("tr-TR")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("ru-RU")]
    public void TheVinylGeometryParsesInARegionWithADecimalComma(string culture) => Sta.Run(() =>
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            foreach (var size in new[] { 96d, 120d, 150.5 })
            {
                Assert.DoesNotContain(",,", PlayerLookView.WedgePath(size));
                var wedge = Geometry.Parse(PlayerLookView.WedgePath(size));
                Assert.InRange(wedge.Bounds.Right, size * 0.45, size * 0.47);
                var arm = Geometry.Parse(PlayerLookView.ArmPath(size));
                Assert.InRange(arm.Bounds.Right, size * 0.9 - 0.1, size * 0.9 + 0.1);
                Assert.InRange(arm.Bounds.Bottom, size * 0.66 - 0.1, size * 0.66 + 0.1);
            }
            TestApplication.Ensure();
            new PlayerLookView(96).Set(PlayerLooks.Vinyl, Cover(), true);
        }
        finally { CultureInfo.CurrentCulture = before; }
    });
}
