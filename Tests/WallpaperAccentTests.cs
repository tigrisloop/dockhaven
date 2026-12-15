using System.Windows.Media;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class WallpaperAccentTests
{
    private static readonly Color DarkSurface = Color.FromRgb(0x18, 0x1C, 0x22);
    private static readonly Color LightSurface = Color.FromRgb(0xF8, 0xF9, 0xFB);

    private static byte[] Picture(Color color, int size = 16)
    {
        var pixels = new byte[size * size * 4];
        for (var i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (color.B, color.G, color.R, 255);
        return pixels;
    }

    [Theory]
    [InlineData(0xE0, 0x30, 0x30)]   // red
    [InlineData(0x30, 0x90, 0xE0)]   // blue
    [InlineData(0x30, 0xC0, 0x60)]   // green
    [InlineData(0xF0, 0xD0, 0x20)]   // yellow, the hardest on a light surface
    [InlineData(0x90, 0x30, 0xD0)]   // purple
    [InlineData(0xFF, 0x80, 0x00)]   // orange
    public void TheAccentIsReadableOnBothSurfacesAndKeepsTheHue(byte r, byte g, byte b)
    {
        var picture = Picture(Color.FromRgb(r, g, b));
        foreach (var surface in new[] { DarkSurface, LightSurface })
        {
            var accent = WallpaperAccent.Choose(picture, 16, 16, surface);
            Assert.NotNull(accent);
            Assert.True(GlassQuality.Contrast(accent!.Value, surface) >= 4.5, $"{accent} on {surface}");
            var onAccent = WallpaperAccent.OnAccent(accent.Value);
            Assert.True(GlassQuality.Contrast(onAccent, accent.Value) >= 4.5, $"{onAccent} on {accent}");
            var (want, _, _) = WallpaperAccent.Hsl(r / 255.0, g / 255.0, b / 255.0);
            var (got, _, _) = WallpaperAccent.Hsl(accent.Value.R / 255.0, accent.Value.G / 255.0, accent.Value.B / 255.0);
            var distance = Math.Abs(want - got);
            Assert.True(Math.Min(distance, 1 - distance) < 0.03, $"hue {want:0.000} became {got:0.000}");
        }
    }

    [Theory]
    [InlineData(0x80, 0x80, 0x80)]
    [InlineData(0x00, 0x00, 0x00)]
    [InlineData(0xFF, 0xFF, 0xFF)]
    [InlineData(0x70, 0x78, 0x72)]   // nearly grey
    public void APictureWithoutColourChangesNothing(byte r, byte g, byte b) =>
        Assert.Null(WallpaperAccent.Choose(Picture(Color.FromRgb(r, g, b)), 16, 16, DarkSurface));

    [Fact]
    public void ABadBufferIsRefusedNotCrashed()
    {
        Assert.Null(WallpaperAccent.Choose([], 16, 16, DarkSurface));
        Assert.Null(WallpaperAccent.Choose(new byte[8], 0, 0, DarkSurface));
        Assert.Null(WallpaperAccent.Choose(new byte[8], 16, 16, DarkSurface));
    }

    [Fact]
    public void TheSettingIsOffByDefault() => Assert.False(new Dockhaven.Models.DockSettings().AccentFromWallpaper);

    [Fact]
    public void RedsOnEitherSideOfTheHueSeamStayRed()
    {
        // Half the picture at hue 355 degrees, half at 5 degrees: the average must be red, not green.
        var size = 16;
        var pixels = new byte[size * size * 4];
        for (var i = 0; i < size * size; i++)
        {
            var color = WallpaperAccent.FromHsl(i % 2 == 0 ? 355 / 360.0 : 5 / 360.0, 0.8, 0.5);
            (pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2], pixels[i * 4 + 3]) = (color.B, color.G, color.R, 255);
        }
        var accent = WallpaperAccent.Choose(pixels, size, size, DarkSurface)!.Value;
        var (hue, _, _) = WallpaperAccent.Hsl(accent.R / 255.0, accent.G / 255.0, accent.B / 255.0);
        Assert.True(hue < 0.03 || hue > 0.97, $"hue {hue}");
    }
}
