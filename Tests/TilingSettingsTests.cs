using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Tiling;

namespace Dockhaven.Tests;

[Collection("UiText")]
public class TilingSettingsTests
{
    [Fact]
    public void NoRecordAndNoSwitchedOnDisplayMeanOff()
    {
        Assert.False(new TilingSettings().On);
        Assert.False(new TilingSettings { Displays = new() { ["a"] = new() } }.On);
        Assert.Empty(new TilingSettings { Displays = new() { ["a"] = new() } }.Choices());
        var on = new TilingSettings { Displays = new() { ["a"] = new() { Enabled = true }, ["b"] = new() } };
        Assert.True(on.On);
        Assert.Equal(new TilingChoice(TilingLayout.Bsp, 8), Assert.Single(on.Choices()).Value);
    }

    [Fact]
    public void ValuesOfAFileArePutBackIntoRange()
    {
        var read = new TilingSettings
        {
            Displays = new()
            {
                ["a"] = new() { Enabled = true, Layout = "rows", Gap = 500 },
                ["b"] = new() { Layout = "7", Gap = -3 },
                ["c"] = null!,
                [" "] = new() { Enabled = true },
                ["A"] = new() { Enabled = true, Layout = "Columns" }
            }
        }.Clean();
        Assert.Equal(["a", "b"], read.Displays!.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(new TilingDisplay { Enabled = true, Layout = "Rows", Gap = TilingSettings.MaxGap }, read.Displays["a"]);
        Assert.Equal(new TilingDisplay { Layout = "Bsp", Gap = 0 }, read.Displays["b"]);
        Assert.Same(read, read.Clean());
    }

    [Fact]
    public void AFloatRuleAloneIsKeptAndDecidesWhichWindowsFloat()
    {
        var rules = new Dictionary<string, AppWindowRule>(StringComparer.OrdinalIgnoreCase);
        AppRules.Set(rules, @"C:\Tools\app.exe", new() { Float = true });
        Assert.True(Assert.Single(AppRules.Clean(rules)).Value.Float);
        var window = new TrackedWindow(1, "App", @"c:\tools\APP.exe");
        Assert.True(AppRules.Floats(rules, window));
        Assert.False(AppRules.Floats(rules, window with { ExecutablePath = @"C:\Tools\other.exe" }));
        AppRules.Set(rules, @"C:\Tools\app.exe", rules[@"C:\Tools\app.exe"] with { Float = false });
        Assert.Empty(rules);
    }

    /// <summary>The float rule of a window the dock's list does not have yet: the same program path as the list would give.</summary>
    [Fact]
    public void AWindowsAppIsToldWithoutTheWindowList() => Sta.Run(() =>
    {
        using var window = new UnseenWindow();
        Assert.Equal(Environment.ProcessPath, NativeWindowTracker.Describe(window.Handle)!.ExecutablePath, ignoreCase: true);
    });

    [Fact]
    public void OnlyThePauseRowHasKeysOfItsOwnAndOnlyWhileTilingIsOn()
    {
        var rows = ShortcutActions.All.Where(action => action.Id.StartsWith("tiling", StringComparison.Ordinal)).ToList();
        Assert.Equal(TilingCommands.All.Select(command => "tiling" + command.Id), rows.Select(row => row.Id));
        Assert.Equal("tilingpause", Assert.Single(rows, row => row.Default is not null).Id);
        var pause = rows.Single(row => row.Id == "tilingpause");
        Assert.False(ShortcutActions.Resolve(new(), fullDock: false).Single(row => row.Action == pause).Active);
        var on = new DockSettings { Tiling = new() { Displays = new() { ["a"] = new() { Enabled = true } } } };
        Assert.True(ShortcutActions.Resolve(on, fullDock: false).Single(row => row.Action == pause).Active);
    }

    [Fact]
    public void TheSettingsPlaceSwitchesADisplayOnAndKeepsItsLayoutAndGap() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        Assert.NotNull(FeaturePages.ById("Tiling")!.Builder);
        var page = new Page();
        Assert.Equal(0, page.Saves);
        var on = page.All<CheckBox>();
        Assert.Equal(2, on.Count);
        Assert.All(on, box => Assert.False(box.IsChecked));
        on[1].IsChecked = true;
        var combos = page.All<ComboBox>();
        Assert.Equal(4, combos.Count);
        combos[2].SelectedIndex = (int)TilingLayout.Monocle;
        combos[3].SelectedItem = combos[3].Items.Cast<ComboBoxItem>().Single(item => (int)item.Tag == 16);
        Assert.Equal(new TilingDisplay { Enabled = true, Layout = "Monocle", Gap = 16 }, page.Now.Displays!["B"]);
        Assert.False(page.Now.Displays.ContainsKey("A"));
        Assert.All(on.Cast<Control>().Concat(combos), control => Assert.NotEmpty(AutomationProperties.GetName(control)));
        on[1].IsChecked = false;
        Assert.False(page.Now.On);
        Assert.Equal("Monocle", page.Now.Displays["B"].Layout);
    });

    [Fact]
    public void TheSettingsPlaceWarnsOnlyWhileFancyZonesRunsAndFollowsChangedSettings() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var page = new Page();
        var warning = page.All<TextBlock>().Single(text => text.Text == UiText.Get("Tiling_FancyZones"));
        Assert.Equal(Visibility.Collapsed, warning.Visibility);
        page.FancyZonesRuns = true;
        page.Now = new TilingSettings { Displays = new() { ["A"] = new() { Enabled = true, Gap = 5 } } };
        page.Refresh();
        Assert.Equal(Visibility.Visible, warning.Visibility);
        Assert.True(page.All<CheckBox>()[0].IsChecked);
        Assert.Equal(5, ((ComboBoxItem)page.All<ComboBox>()[1].SelectedItem).Tag);
    });

    private sealed class Page
    {
        internal readonly StackPanel Panel = new();
        internal TilingSettings Now = new();
        internal bool FancyZonesRuns;
        internal int Saves;
        internal readonly Action Refresh;

        internal Page() => Refresh = SettingsWindow.TilingControls(Panel, () => Now,
            (key, change) => { Saves++; Now = Now.With(key, change); },
            () => [new Display(1, "A", new(0, 0, 1920, 1040), true), new Display(2, "B", new(1920, 0, 1080, 1920), false)],
            () => FancyZonesRuns, _ => { });

        internal List<T> All<T>() where T : DependencyObject => Walk(Panel).OfType<T>().ToList();
        private static IEnumerable<DependencyObject> Walk(DependencyObject node) =>
            LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>().SelectMany(Walk).Prepend(node);
    }

    [Fact]
    public void BackupCarriesLayoutAndFloatRulesButCannotEnableTilingOnAnotherDisplay()
    {
        var source = Directory.CreateTempSubdirectory("dockhaven-tiling-source-").FullName;
        var target = Directory.CreateTempSubdirectory("dockhaven-tiling-target-").FullName;
        const string filename = "feature-settings.json";
        const string rulePath = @"C:\Tools\app.exe";
        File.WriteAllText(Path.Combine(source, filename), """
            { "Tiling": { "Displays": {
                "first": { "Enabled": true, "Layout": "Rows", "Gap": 24 },
                "second": { "Enabled": true, "Layout": "Monocle", "Gap": 16 }
            } } }
            """);
        File.WriteAllText(Path.Combine(target, filename), """
            { "Tiling": { "Displays": { "first": { "Enabled": true } } } }
            """);
        File.WriteAllText(Path.Combine(source, "settings.json"), """
            { "WindowRules": { "C:\\Tools\\app.exe": { "Float": true } } }
            """);

        var zip = Path.Combine(source, "backup.zip");
        SettingsBackup.Export(source, zip);
        SettingsBackup.Import(target, zip);
        var prefs = Preferences.Parse(File.ReadAllText(Path.Combine(target, "settings.json")))!;
        Assert.True(prefs.WindowRules.ContainsKey(rulePath));
        using var feature = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(target, filename)));
        var displays = feature.RootElement.GetProperty("Tiling").GetProperty("Displays");
        Assert.True(displays.GetProperty("first").GetProperty("Enabled").GetBoolean());
        var second = displays.GetProperty("second");
        Assert.False(second.TryGetProperty("Enabled", out var enabled) && enabled.GetBoolean());
        Assert.Equal("Monocle", second.GetProperty("Layout").GetString());
        Assert.Equal(16, second.GetProperty("Gap").GetInt32());
    }

    [Theory]
    [InlineData("tilingpause")]
    [InlineData("tilingfocusLeft")]
    [InlineData("tilingswapLeft")]
    [InlineData("tilingresizeLeft")]
    [InlineData("tilingfloat")]
    [InlineData("tilingretile")]
    public void ARecordedTilingShortcutTakesNoKeysUntilADisplayOptsIn(string id)
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-tiling-keys-").FullName;
        var path = Path.Combine(folder, "feature-settings.json");
        var store = new DockSettingsStore(path);
        var action = Assert.Single(ShortcutActions.All, row => row.Id == id);
        Assert.True(KeyChord.TryParse("Alt+Shift+F9", out var chord));
        var off = ShortcutActions.Assign(new(), action.Id, chord);
        Assert.False(ShortcutActions.Resolve(off, fullDock: false).Single(row => row.Action == action).Active);

        File.WriteAllText(path, """{ "Tiling": { "Displays": { "first": { "Enabled": true } } } }""");
        var (on, error) = store.Load();
        Assert.Null(error);
        on = ShortcutActions.Assign(on, id, chord);
        Assert.True(ShortcutActions.Resolve(on, fullDock: false).Single(row => row.Action == action).Active);
    }
}