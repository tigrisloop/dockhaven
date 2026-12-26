using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection("UiText")]
public sealed class SnippetSettingsTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dockhaven-snippetui-");

    public void Dispose() => _folder.Delete(true);

    private string At(string name) => Path.Combine(_folder.FullName, name);

    [Fact]
    public void SettingsAreOffUntilChosenAndSurviveASave()
    {
        var store = new DockSettingsStore(At("feature-settings.json"));
        Assert.Null(store.Load().Settings.Snippets);
        Assert.False(new SnippetsSettings().Enabled);
        store.Save(store.Load().Settings with { Snippets = new() { Enabled = true, ExcludedApps = new string('a', 5000) } });
        var read = store.Load().Settings.Snippets!;
        Assert.True(read.Enabled);
        Assert.Equal(SnippetsSettings.MaxExcluded, read.ExcludedApps.Length);
        Assert.Equal("", new SnippetsSettings { ExcludedApps = null! }.Clean().ExcludedApps);
    }

    [Theory]
    [InlineData(null, false)] // a PC that never had the feature
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ARestoreNeverSwitchesSnippetsOn(bool? local, bool expected)
    {
        var theirs = Directory.CreateDirectory(At("theirs")).FullName;
        new DockSettingsStore(Path.Combine(theirs, "feature-settings.json")).Save(new(Snippets: new() { Enabled = true, ExcludedApps = "theirs" }));
        File.WriteAllText(Path.Combine(theirs, "snippets.json"), """[{"keyword":";secret","text":"private text"}]""");
        var zip = At("backup.zip");
        SettingsBackup.Export(theirs, zip);
        using (var archive = ZipFile.OpenRead(zip)) Assert.DoesNotContain(archive.Entries, e => e.Name == "snippets.json");

        var mine = Directory.CreateDirectory(At("mine")).FullName;
        var path = Path.Combine(mine, "feature-settings.json");
        new DockSettingsStore(path).Save(new(Snippets: local is null ? null : new() { Enabled = local.Value, ExcludedApps = "mine" }));
        SettingsBackup.Import(mine, zip);

        var restored = new DockSettingsStore(path).Load().Settings.Snippets;
        Assert.Equal(expected, restored?.Enabled == true);
        Assert.Equal(local is null ? "" : "mine", restored?.ExcludedApps ?? "");
    }

    /// <summary>The controls of the Settings place on their own, with what they save and say kept here.</summary>
    private sealed class Place
    {
        internal readonly StackPanel Panel = new();
        internal SnippetsSettings Settings = new();
        internal readonly List<(string Text, bool Error)> Said = [];
        internal string? Picked;
        internal readonly Action Show;

        internal Place(SnippetStore store) => Show = SettingsWindow.SnippetControls(Panel, store, () => Settings,
            change => Settings = change(Settings).Clean(), (text, error) => Said.Add((text, error)), _ => Picked);

        internal T Named<T>(string key) where T : FrameworkElement =>
            Walk(Panel).OfType<T>().Single(c => AutomationProperties.GetName(c) == UiText.Get(key));

        internal void Click(string key) => Named<Button>(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        private static IEnumerable<DependencyObject> Walk(DependencyObject node)
        {
            yield return node;
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
                foreach (var inner in Walk(child))
                    yield return inner;
        }
    }

    [Fact]
    public void SnippetsAreAddedChangedAndDeletedInSettings() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        Assert.NotNull(FeaturePages.ById("Snippets")!.Builder);
        var store = new SnippetStore(At("snippets.json"));
        var place = new Place(store);
        var list = place.Named<ListBox>("SnippetsList");
        var keyword = place.Named<TextBox>("SnippetsKeyword");
        var text = place.Named<TextBox>("SnippetsText");

        keyword.Text = ";addr";
        text.Text = "1 Main St\r\nTown";
        place.Click("SnippetsSave");
        Assert.Equal([new(";addr", "1 Main St\r\nTown")], store.All);
        Assert.Single(list.Items);
        Assert.Equal((UiText.Get("SnippetsSaved"), false), Assert.Single(place.Said));

        list.SelectedIndex = -1;
        list.SelectedIndex = 0;
        Assert.Equal(";addr", keyword.Text);
        text.Text = "2 Main St";
        place.Click("SnippetsSave"); // the chosen one is changed, not doubled
        Assert.Equal([new(";addr", "2 Main St")], store.All);

        place.Click("SnippetsNew");
        Assert.Equal("", keyword.Text);
        keyword.Text = "x";
        text.Text = "short";
        place.Click("SnippetsSave");
        Assert.Equal((UiText.Get("SnippetsBadKeyword"), true), place.Said[^1]);
        Assert.Single(store.All);

        list.SelectedIndex = 0;
        place.Click("SnippetsDelete");
        Assert.Equal((UiText.Get("SnippetsDeleted"), false), place.Said[^1]); // it replaces the old error
        Assert.Empty(store.All);
        Assert.Empty(list.Items);
        Assert.Equal("", keyword.Text);
    });

    [Fact]
    public void TheSwitchTheExcludedProgramsAndTheFiles() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var store = new SnippetStore(At("snippets.json"));
        var place = new Place(store);
        var on = place.Named<CheckBox>("SnippetsSwitch");
        on.IsChecked = true;
        Assert.True(place.Settings.Enabled);
        on.IsChecked = false;
        Assert.False(place.Settings.Enabled);

        var excluded = place.Named<TextBox>("SnippetsExcluded");
        excluded.Text = " keepass.exe ";
        Assert.Equal("keepass.exe", place.Settings.ExcludedApps);

        File.WriteAllText(At("in.json"), """[{"keyword":";a1","text":"one"}]""");
        place.Click("SnippetsImport"); // nothing picked: nothing happens
        Assert.Empty(store.All);
        place.Picked = At("in.json");
        place.Click("SnippetsImport");
        Assert.Equal((UiText.Format("SnippetsImported", 1, 0), false), place.Said[^1]);
        Assert.Single(place.Named<ListBox>("SnippetsList").Items);

        place.Picked = At("out.json");
        place.Click("SnippetsExport");
        Assert.Contains(";a1", File.ReadAllText(At("out.json")));

        place.Picked = At("missing.json");
        place.Click("SnippetsImport");
        Assert.Equal((UiText.Get("SnippetsImportFailed"), true), place.Said[^1]);

        place.Settings = new() { Enabled = true, ExcludedApps = "putty" }; // changed elsewhere
        place.Show();
        Assert.True(on.IsChecked);
        Assert.Equal("putty", excluded.Text);
    });
}
