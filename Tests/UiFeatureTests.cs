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
