using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class GlassQualityTests
{
    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Dockhaven.csproj"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Dockhaven.csproj not found above the test folder.");
    }

    private static Color PaletteColor(AppTheme theme, string key)
    {
        var xaml = File.ReadAllText(Path.Combine(Root(), "Design", "Palettes", theme + ".xaml"));
        var match = Regex.Match(xaml, $"x:Key=\"{key}\" Color=\"#([0-9A-Fa-f]{{8}})\"");
        Assert.True(match.Success, $"{theme} palette has no {key}");
        var hex = match.Groups[1].Value;
        return Color.FromArgb(Convert.ToByte(hex[..2], 16), Convert.ToByte(hex[2..4], 16), Convert.ToByte(hex[4..6], 16), Convert.ToByte(hex[6..], 16));
    }

    /// <summary>The worst things a dense surface can sit on: a white page, a black desktop, a mid grey photo.</summary>
    private static readonly Color[] Backdrops = [Colors.White, Colors.Black, Color.FromRgb(0x80, 0x80, 0x80), Color.FromRgb(0xFF, 0xFF, 0x00), Color.FromRgb(0x00, 0xA0, 0xFF)];

    [Theory]
    [InlineData(AppTheme.Dark, GlassLevel.Full)]
    [InlineData(AppTheme.Dark, GlassLevel.Frosted)]
    [InlineData(AppTheme.Dark, GlassLevel.Solid)]
    [InlineData(AppTheme.Light, GlassLevel.Full)]
    [InlineData(AppTheme.Light, GlassLevel.Frosted)]
    [InlineData(AppTheme.Light, GlassLevel.Solid)]
    public void TextKeepsFourPointFiveToOneOnEveryBackdrop(AppTheme theme, GlassLevel level)
    {
        var tint = GlassQuality.Tint(theme);
        tint.A = GlassQuality.DenseAlpha(theme, level);
        foreach (var backdrop in Backdrops)
        {
            var surface = GlassQuality.Over(tint, backdrop);
            foreach (var key in new[] { "TextPrimary", "TextSecondary" })
                Assert.True(GlassQuality.Contrast(PaletteColor(theme, key), surface) >= 4.5,
                    $"{theme}/{level}: {key} over {backdrop} gives {GlassQuality.Contrast(PaletteColor(theme, key), surface):0.00}");
            Assert.True(GlassQuality.Contrast(PaletteColor(theme, "StrokeFocus"), surface) >= 3,
                $"{theme}/{level}: focus ring over {backdrop}");
        }
    }

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void MenusAreNeverThinnerThanDenseTextSurfaces(AppTheme theme)
    {
        foreach (var level in Enum.GetValues<GlassLevel>())
            Assert.True(GlassQuality.MenuAlpha(theme, level) >= GlassQuality.DenseAlpha(theme, level));
    }

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void LevelsGetDenserAndSolidIsOpaque(AppTheme theme)
    {
        Assert.True(GlassQuality.DenseAlpha(theme, GlassLevel.Full) < GlassQuality.DenseAlpha(theme, GlassLevel.Frosted));
        Assert.True(GlassQuality.DenseAlpha(theme, GlassLevel.Frosted) < GlassQuality.DenseAlpha(theme, GlassLevel.Solid));
        Assert.Equal(0xFF, GlassQuality.DenseAlpha(theme, GlassLevel.Solid));
        Assert.Equal(0xFF, GlassQuality.DockAlpha(GlassLevel.Solid, 0x10));
        Assert.Equal(0x40, GlassQuality.DockAlpha(GlassLevel.Full, 0x40));
    }

    [Fact]
    public void ContrastMathMatchesTheKnownExtremes()
    {
        Assert.Equal(21, GlassQuality.Contrast(Colors.Black, Colors.White), 3);
        Assert.Equal(1, GlassQuality.Contrast(Colors.White, Colors.White), 3);
        Assert.Equal(Color.FromRgb(128, 128, 128), GlassQuality.Over(Color.FromArgb(128, 255, 255, 255), Colors.Black), new ColorComparer());
    }

    private sealed class ColorComparer : IEqualityComparer<Color>
    {
        public bool Equals(Color a, Color b) => Math.Abs(a.R - b.R) <= 1 && Math.Abs(a.G - b.G) <= 1 && Math.Abs(a.B - b.B) <= 1;
        public int GetHashCode(Color c) => 0;
    }

    [Theory]
    [InlineData(0, true, false, false, false, GlassLevel.Full)]
    [InlineData(1, true, false, false, false, GlassLevel.Frosted)]
    [InlineData(2, true, false, false, false, GlassLevel.Solid)]
    [InlineData(0, false, false, false, false, GlassLevel.Solid)] // Windows transparency off
    [InlineData(1, true, true, false, false, GlassLevel.Solid)]   // high contrast
    [InlineData(0, true, false, true, false, GlassLevel.Solid)]   // battery saver
    [InlineData(0, true, false, false, true, GlassLevel.Solid)]   // capture failed
    [InlineData(7, true, false, false, false, GlassLevel.Full)]   // unknown value
    public void SolidReplacesGlassWhenWindowsAsksForIt(int setting, bool transparency, bool highContrast, bool battery, bool capture, GlassLevel expected) =>
        Assert.Equal(expected, GlassQuality.Resolve(setting, transparency, highContrast, battery, capture));

    [Fact]
    public void ThemeFileNamesTheSharedSurfaceResourcesAndTheWriterFillsThem()
    {
        var xaml = File.ReadAllText(Path.Combine(Root(), "Design", "Theme.xaml"));
        string[] keys = ["SurfaceTint", "SurfaceTintBrush", "SurfaceBorderBrush", "SurfaceShadowColor", "SurfaceCornerRadius", "SurfaceTintOpacity"];
        foreach (var key in keys) Assert.Contains($"x:Key=\"{key}\"", xaml);
        var written = new System.Windows.ResourceDictionary();
        GlassQuality.WriteTo(written, AppTheme.Dark, GlassLevel.Frosted, 0.9);
        foreach (var key in keys) Assert.True(written.Contains(key), key);
        Assert.Equal(GlassQuality.DenseAlpha(AppTheme.Dark, GlassLevel.Frosted), ((Color)written["SurfaceTint"]).A);
    }

    [Fact]
    public void DefaultsKeepTheCurrentLook()
    {
        var settings = new DockSettings();
        Assert.Equal(0, settings.GlassQuality);
        Assert.Equal(0, settings.CatCoat);
        Assert.Equal(1, settings.CatActivity);
    }
}
