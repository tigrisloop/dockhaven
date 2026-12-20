using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class GlassLensTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhiteTextKeepsAATextContrastOverPureWhite(bool maximized) =>
        Assert.True(LensMath.WhiteContrast(1.0, LensMath.VeilAlpha(maximized)) >= 4.5);

    [Fact]
    public void AWeakerVeilWouldFailTheContrastRule() => Assert.True(LensMath.WhiteContrast(1.0, 0.33) < 4.5);

    [Fact]
    public void TheLensStaysOffWhereItMustNot()
    {
        Assert.Equal("LensNotHighContrast", LensMath.WhyNot(true, false, false, true));
        Assert.Equal("LensNotPowerSaver", LensMath.WhyNot(false, true, false, true));
        Assert.Equal("LensNotSolid", LensMath.WhyNot(false, false, true, true));
        Assert.Equal("LensNoCapture", LensMath.WhyNot(false, false, false, false));
        Assert.Null(LensMath.WhyNot(false, false, false, true));
        Assert.False(new LensSettings().Enabled);
    }

    [Fact]
    public void ImportedValuesAreClamped()
    {
        var s = new LensSettings(true, 900, -5, 101, 1000).Clean();
        Assert.Equal((100, 0, 100, 100), (s.Refraction, s.Aberration, s.Highlight, s.Blur));
    }

    private static BitmapSource Busy(int w, int h)
    {
        var px = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var white = ((x / 12) + (y / 12)) % 2 == 0;
                var i = (y * w + x) * 4;
                px[i] = px[i + 1] = px[i + 2] = (byte)(white ? 255 : 0);
                px[i + 2] = (byte)(white ? 255 : 200 * x / w);
                px[i + 3] = 255;
            }
        var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        b.Freeze();
        return b;
    }

    private static T OnSta<T>(Func<T> work)
    {
        T result = default!; Exception? error = null;
        var t = new Thread(() => { try { result = work(); } catch (Exception e) { error = e; } });
        t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
        if (error is not null) throw new Exception("STA failed", error);
        return result;
    }

    private static byte[] Pixels(BitmapSource s) { var p = new byte[s.PixelWidth * s.PixelHeight * 4]; s.CopyPixels(p, s.PixelWidth * 4, 0); return p; }

    [Theory]
    [InlineData(480, 80)]
    [InlineData(80, 480)]
    public void TheShaderBendsTheEdgesAndKeepsEveryPixelReadable(int width, int height)
    {
        var (lens, flat, w, h) = OnSta(() =>
        {
            var frame = Busy(width, height);
            var a = GlassLens.Render(frame, new LensSettings(true, 100, 100, 100, 0), 24, false)!;
            var b = GlassLens.Render(frame, new LensSettings(true, 0, 0, 0, 0), 24, false)!;
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(a));
            var dir = Path.Combine(Path.GetTempPath(), "dockhaven-lens"); Directory.CreateDirectory(dir);
            using (var f = File.Create(Path.Combine(dir, $"lens-{width}x{height}.png"))) png.Save(f);
            var png2 = new PngBitmapEncoder(); png2.Frames.Add(BitmapFrame.Create(b));
            using (var f = File.Create(Path.Combine(dir, $"flat-{width}x{height}.png"))) png2.Save(f);
            return (Pixels(a), Pixels(b), a.PixelWidth, a.PixelHeight);
        });
        // The middle of the dock is not touched by the lens: same as the flat render.
        var mid = ((h / 2) * w + w / 2) * 4;
        Assert.Equal(flat[mid], lens[mid]); Assert.Equal(flat[mid + 1], lens[mid + 1]);
        // The edge is different (bent, split colours, rim).
        var edge = w > h ? (2 * w + w / 2) * 4 : (h / 2 * w + 2) * 4;
        Assert.NotEqual((flat[edge], flat[edge + 1], flat[edge + 2]), (lens[edge], lens[edge + 1], lens[edge + 2]));
        // Even over a black and white checkerboard with the rim at full strength, no pixel is bright enough to hurt white text beyond the veil's limit
        // (the rim is a thin line; the body of the glass stays dark).
        var bodyBrightest = 0;
        var insetX = w > h ? 40 : 12;
        var insetY = w > h ? 12 : 40;
        for (var y = insetY; y < h - insetY; y++) for (var x = insetX; x < w - insetX; x++) bodyBrightest = Math.Max(bodyBrightest, lens[(y * w + x) * 4 + 1]);
        Assert.True(LensMath.WhiteContrast(bodyBrightest / 255.0, 0) >= 4.5, "brightest body pixel " + bodyBrightest);
    }
}
