using System.Windows.Media;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class MusicTintTests
{
    [Fact]
    public void IsOffByDefaultAndOldSettingsLoad()
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<DockSettings>("{}");
        Assert.False(settings!.MusicTint);
    }

    [Fact]
    public void AlbumArtColourAlwaysReadableOnTheSurface()
    {
        // A saturated red cover: the chosen accent must still reach 4.5:1 on a dark and on a light surface.
        var pixels = new byte[48 * 48 * 4];
        for (var i = 0; i < pixels.Length; i += 4) { pixels[i] = 20; pixels[i + 1] = 30; pixels[i + 2] = 220; pixels[i + 3] = 255; }
        foreach (var surface in new[] { Color.FromRgb(20, 22, 28), Color.FromRgb(245, 245, 247) })
        {
            var accent = WallpaperAccent.Choose(pixels, 48, 48, surface);
            Assert.NotNull(accent);
            Assert.True(GlassQuality.Contrast(accent!.Value, surface) >= 4.5);
        }
    }

    [Fact]
    public void GreyCoverGivesNoAccent()
    {
        var pixels = new byte[48 * 48 * 4];
        Array.Fill(pixels, (byte)128);
        Assert.Null(WallpaperAccent.Choose(pixels, 48, 48, Color.FromRgb(20, 22, 28)));
    }
}
