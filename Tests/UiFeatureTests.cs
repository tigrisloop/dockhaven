using System.Globalization;
using System.IO;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class UiFeatureTests
{
    [Theory]
    [InlineData("Résumé", "Editor", "resume", true)]
    [InlineData("Draft", "Editor", "EDIT", true)]
    [InlineData("Draft", "Editor", "", true)]
    [InlineData("Draft", "Editor", "elsewhere", false)]
    public void GridSearchMatchesTitlesAndApps(string title, string process, string query, bool expected)
    {
        var entry = new AltTabSwitcher.Entry(0, title, process, 100, 100, false);
        Assert.Equal(expected, AltTabSwitcher.MatchesGridSearch(entry, query, CultureInfo.InvariantCulture.CompareInfo));
    }

    [Theory]
    [InlineData("ms-settings:sound", true)]
    [InlineData("MS-SETTINGS:SOUND", true)]
    [InlineData("ms-settings:sound?parameter=1", false)]
    [InlineData("ms-settings:other", false)]
    [InlineData(@"\\example.invalid\tools\run.exe", false)]
    public void QuickSearchPinsKeepTheShortcutAllowlist(string target, bool allowed) =>
        Assert.Equal(allowed, ShortcutPolicy.Allowed(target));

    [Fact]
    public void PresetTextRemainsReadableOnItsSurfaces()
    {
        foreach (var theme in ThemeStyles.All.Where(theme => theme.Id != ThemeStyles.Glass))
        foreach (var text in new[] { theme.Text, theme.TextSecondary })
        foreach (var surface in new[] { theme.DockTop, theme.DockBottom, theme.Tile, theme.Popup })
        {
            var foreground = Luminance(text);
            var background = Luminance(surface);
            var ratio = (Math.Max(foreground, background) + .05) / (Math.Min(foreground, background) + .05);
            Assert.True(ratio >= 4.5, $"{theme.Id}: {text} on {surface} has {ratio:F2}:1 contrast.");
        }

        static double Luminance(string hex)
        {
            static double Linear(byte channel)
            {
                var value = channel / 255d;
                return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
            }

            var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
            return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
        }
    }

    [Fact]
    public void DiagnosticDraftAllowsOnlyAValidCrashCode()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "80004005");
            var code = DiagnosticReport.ReadCrash(file);
            Assert.Equal("0x80004005", code);
            Assert.Contains("0x80004005", DiagnosticReport.DraftBody(code));
            Assert.DoesNotContain("80004005", DiagnosticReport.DraftBody(null));

            File.WriteAllText(file, "80004005\nUser profile and exception message");
            Assert.Null(DiagnosticReport.ReadCrash(file));
        }
        finally { File.Delete(file); }
    }
}
