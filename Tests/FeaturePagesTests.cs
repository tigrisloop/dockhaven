using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection("UiText")]
public class FeaturePagesTests
{
    private static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;

    [Fact]
    public void EveryPageHasItsOwnIdAndATitle()
    {
        Assert.Equal(FeaturePages.All.Length, FeaturePages.All.Select(p => p.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(FeaturePages.All, page => Assert.NotEqual("SetPage_" + page.Id, page.Title));
    }

    /// <summary>A misspelled method name would leave a finished feature without its settings, and nothing else would notice.</summary>
    [Fact]
    public void EveryPanelMethodBelongsToAPage()
    {
        var methods = typeof(SettingsWindow).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Where(m => m.Name.StartsWith("Build", StringComparison.Ordinal) && m.GetParameters() is [{ ParameterType: var type }] && type == typeof(StackPanel));
        Assert.All(methods, m => Assert.Contains(FeaturePages.All, page => page.Builder == m));
    }

    [Fact]
    public void SearchOffersOnlyWhatIsBuilt()
    {
        Assert.Empty(FeaturePages.Find("Tiling", Compare, _ => false));
        var found = Assert.Single(FeaturePages.Find("tile windows", Compare, _ => true));
        Assert.Equal("dockhaven-settings:Tiling", found.Page.Target);
        Assert.Empty(FeaturePages.Find("t", Compare, _ => true));
    }

    [Fact]
    public void OnlyASearchOrTheAppOpensAPage() => Assert.False(ShortcutPolicy.Allowed(FeaturePages.All[0].Target));

    [Fact]
    public void AnOldFileHasNoFeatureRecordsAndARecordSurvivesARoundTrip()
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-features-");
        try
        {
            var path = Path.Combine(folder.FullName, "feature-settings.json");
            File.WriteAllText(path, """{ "Theme": "Light", "Magnify": false }""");
            var store = new DockSettingsStore(path);
            var (old, error) = store.Load();
            Assert.Null(error);
            Assert.Equal(AppTheme.Light, old.Theme);
            var records = typeof(DockSettings).GetProperties().Where(p => p.PropertyType.Namespace == "Dockhaven.Models" && p.PropertyType.Name == p.Name + "Settings" && FeaturePages.ById(p.Name) is not null).ToList();
            Assert.True(records.Count > 30);
            Assert.All(records, p => Assert.Null(p.GetValue(old)));

            Assert.Null(store.Save(old with { Mars = new MarsSettings(), Tiling = new TilingSettings() }));
            var (saved, _) = store.Load();
            Assert.NotNull(saved.Mars);
            Assert.NotNull(saved.Tiling);
            Assert.Null(saved.Snippets);
        }
        finally { folder.Delete(true); }
    }
}
