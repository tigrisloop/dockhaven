using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dockhaven.Tests;

public class AltTabFaceTests
{
    private static byte AlphaAt(BitmapSource image, int x, int y)
    {
        var pixel = new byte[4];
        image.CopyPixels(new System.Windows.Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return pixel[3];
    }

    [Fact]
    public void FaceHasRoundedCornersAndALabelStripUnderTheWindow() => Sta.Run(() =>
    {
        var picture = BitmapSource.Create(1600, 900, 96, 96, PixelFormats.Bgra32, null, Enumerable.Repeat((byte)255, 1600 * 900 * 4).ToArray(), 1600 * 4);
        var face = FlipOverlay.Face(new AltTabSwitcher.Entry(1, "Title", "App", 1600, 900, false), picture, null);
        var windowHeight = (int)Math.Round(960d * 900 / 1600);
        Assert.Equal(960, face.PixelWidth);
        Assert.True(face.PixelHeight > windowHeight + 40); // room for the name under the window
        Assert.Equal(0, AlphaAt(face, 0, 0));              // rounded: the corner is empty
        Assert.Equal(255, AlphaAt(face, 480, windowHeight / 2)); // the window itself
        Assert.Equal(0, AlphaAt(face, 2, windowHeight + 38)); // the strip under the window is clear where there is no text
    });

    [Fact]
    public void AWindowWithoutAPictureStillGetsAFace() => Sta.Run(() =>
    {
        var face = FlipOverlay.Face(new AltTabSwitcher.Entry(1, "Notes", "Editor", 800, 600, true), null, null);
        Assert.Equal(960, face.PixelWidth);
        Assert.Equal(0, AlphaAt(face, 0, 0));
        Assert.Equal(255, AlphaAt(face, 480, 40));
    });
}
