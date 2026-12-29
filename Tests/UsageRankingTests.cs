using System.IO;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

/// <summary>One usage store orders Quick Search, the Start menu and the app screen: inside each name-match tier, the most used first.</summary>
[Collection("UiText")]
public sealed class UsageRankingTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dockhaven-usage-").FullName;
    private readonly Func<string> _path = AppUsage.FilePath;
    private readonly Func<bool> _enabled = AppUsage.Enabled;
    private readonly Func<IEnumerable<(string Id, double Score)>> _windows = AppUsage.WindowsCounts;
    private int _windowsReads;

    public UsageRankingTests()
    {
        AppUsage.FilePath = () => Path.Combine(_folder, "app-usage.json");
        AppUsage.Enabled = () => true;
        AppUsage.WindowsCounts = () => { _windowsReads++; return [("windows.app", 7)]; };
    }

    public void Dispose()
    {
        AppUsage.FilePath = _path;
        AppUsage.Enabled = _enabled;
        AppUsage.WindowsCounts = _windows;
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void OwnOpensAddToWhatWindowsCounts()
    {
        AppUsage.Record("windows.app");
        AppUsage.Record("Windows.App");
        AppUsage.Record("file:C:\\a.txt");

        var scores = AppUsage.Scores();

        Assert.Equal(11, scores["windows.app"]);
        Assert.Equal(2, scores["FILE:c:\\A.txt"]);
    }

    [Fact]
    public void SwitchedOffNothingIsReadOrWritten()
    {
        AppUsage.Enabled = () => false;

        AppUsage.Record("one");

        Assert.Empty(AppUsage.Scores());
        Assert.Equal(0, _windowsReads);
        Assert.False(File.Exists(AppUsage.FilePath()));
    }

    [Fact]
    public void ClearEmptiesOwnCountsAndLeavesWindowsOnes()
    {
        AppUsage.Record("mine");
        AppUsage.Record("windows.app");

        Assert.True(AppUsage.Clear());

        var scores = AppUsage.Scores();
        Assert.False(scores.ContainsKey("mine"));
        Assert.Equal(7, scores["windows.app"]);
        Assert.False(File.Exists(AppUsage.FilePath()));
        Assert.True(AppUsage.Clear()); // nothing there is no failure
    }

    [Fact]
    public void OtherEntriesAreLimitedAndAppsAreKept()
    {
        AppUsage.Record("an.app");
        AppUsage.Record("action:often");
        AppUsage.Record("action:often");
        for (var i = 0; i < AppUsage.MaxOther; i++) AppUsage.Record("file:" + i);

        var scores = AppUsage.Scores();

        Assert.Equal(AppUsage.MaxOther, scores.Keys.Count(k => k.StartsWith("file:") || k.StartsWith("action:")));
        Assert.True(scores.ContainsKey("an.app"));
        Assert.True(scores.ContainsKey("action:often"));
        Assert.False(scores.ContainsKey("file:0")); // the oldest of the least used
        Assert.True(scores.ContainsKey("file:" + (AppUsage.MaxOther - 1))); // the newest is never the one dropped
    }

    [Theory]
    [InlineData("{ cut off")]
    [InlineData("null")]
    public void ADamagedFileIsCopiedBeforeItIsReplaced(string damaged)
    {
        File.WriteAllText(AppUsage.FilePath(), damaged);

        AppUsage.Record("file:a");

        Assert.Equal(damaged, File.ReadAllText(AppUsage.FilePath() + ".bad"));
        Assert.Equal(2, AppUsage.Scores()["file:a"]);
        Assert.False(File.Exists(AppUsage.FilePath() + ".tmp"));
    }

    [Fact]
    public void AFileThatCannotBeReadIsNotSavedOver()
    {
        const string saved = """{"file:old":5}""";
        File.WriteAllText(AppUsage.FilePath(), saved);

        // Another program that lets others write but not read: the read fails, a write would go through.
        using (new FileStream(AppUsage.FilePath(), FileMode.Open, FileAccess.Read, FileShare.Write))
            AppUsage.Record("file:a");
        AppUsage.Record("file:b"); // still not: it is held until Dockhaven starts again

        Assert.Equal(saved, File.ReadAllText(AppUsage.FilePath()));
    }

    [Fact]
    public void ClearAlsoRemovesTheCopiesAndTheLeftovers()
    {
        foreach (var end in new[] { "", ".bad", ".0A1B2C3D.bad", ".tmp" }) File.WriteAllText(AppUsage.FilePath() + end, "{}");
        var other = Path.Combine(_folder, "launchpad.json.bad");
        File.WriteAllText(other, "{}");

        Assert.True(AppUsage.Clear());

        Assert.Equal([other], Directory.GetFiles(_folder));
    }

    [Fact]
    public void TwoNewEntriesStayInAFullListAndOldCountsFade()
    {
        var full = Enumerable.Range(0, AppUsage.MaxOther).ToDictionary(i => "file:old" + i, _ => 2);
        full["an.app"] = 2;
        File.WriteAllText(AppUsage.FilePath(), System.Text.Json.JsonSerializer.Serialize(full));

        for (var day = 0; day < 3; day++)
        {
            AppUsage.Record("workspace:new");
            AppUsage.Record("file:new");
        }

        var scores = AppUsage.Scores();
        Assert.Equal(6, scores["workspace:new"]);
        Assert.Equal(6, scores["file:new"]);
        Assert.Equal(4, scores["an.app"]);
        Assert.Equal(AppUsage.MaxOther, scores.Keys.Count(k => k.StartsWith("file:") || k.StartsWith("workspace:")));
    }

    [Fact]
    public async Task AnExactFileNameComesBeforeAUsedLongerOne()
    {
        SearchWidget.Entry File(string name) => new(name, @"C:\qzx-test\" + name, false);

        var shown = await Shown("qzx", [], [File("qzxbook"), File("qzx")], Scores((@"file:C:\qzx-test\qzxbook", 9)));

        Assert.Equal([@"file:C:\qzx-test\qzx", @"file:C:\qzx-test\qzxbook", "web"], shown);
    }

    [Theory]
    [InlineData("qzx b", "qzx b")]          // not moved: the new order, and its first row
    [InlineData("qzx b", "qzx a", 1)]       // moved down: the rows and the choice stay
    [InlineData("qzx a", "qzx a", 1, 0)]    // moved down and back: Enter still opens what the person saw
    public void CountsThatArriveLateDoNotMoveAChosenStartRow(string selected, string first, params int[] moves) =>
        OnDispatcher(() =>
        {
            AppUsage.WindowsCounts = () => [("b", 9)];
            var favorites = new[] { new StartMenuWindow.Entry("qzx a", () => { }, "a"), new StartMenuWindow.Entry("qzx b", () => { }, "b") };
            var window = (StartMenuWindow)Activator.CreateInstance(typeof(StartMenuWindow),
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null,
                [new Grid(), Edge.Bottom, new DockSettings(), favorites, null, null], null)!;
            window.Search.Text = "qzx";
            foreach (var row in moves) window.Results.SelectedIndex = row;

            QuickSearchHarness.Pump(() => QuickSearchHarness.Field<IReadOnlyDictionary<string, double>>(window, "_scores").Count > 0);

            Assert.Equal(selected, ((StartMenuWindow.Entry)window.Results.SelectedItem).Name);
            Assert.Equal(first, ((StartMenuWindow.Entry)window.Results.Items[0]!).Name);
        });

    [Fact]
    public void TheAppScreenReadsTheCountsOncePerOpening() => OnDispatcher(() =>
    {
        var window = (AppGridWindow)Activator.CreateInstance(typeof(AppGridWindow), nonPublic: true)!;

        // What happens when the refreshed list of apps differs from the cached one.
        typeof(AppGridWindow).GetMethod("Load", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(window, [new List<InstalledApp> { App("qzx") }]);

        Assert.Equal(1, _windowsReads);
    });

    /// <summary>A window that is built but never shown, on a thread with its own message loop (see QuickSearchHarness).</summary>
    private static void OnDispatcher(Action body)
    {
        Sta.Run(() => TestApplication.Ensure());
        Sta.Run(() =>
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(dispatcher));
            try { body(); }
            finally { dispatcher.InvokeShutdown(); }
        });
    }

    [Fact]
    public void EveryKindOfTargetHasItsPrefix()
    {
        Assert.Equal("command:Lock", AppUsage.KeyOf(QuickSearchActions.CommandPrefix + "Lock"));
        Assert.Equal("workspace:" + Id(0), AppUsage.KeyOf(Services.Workspaces.TargetFor(Id(0))));
        Assert.Equal("action:ms-settings:display", AppUsage.KeyOf("ms-settings:display"));
        Assert.Equal(@"file:C:\a.txt", AppUsage.FileKey(@"C:\a.txt"));
    }

    [Fact]
    public async Task QuickSearchOrdersByUseInsideATierAndBeforeTheListIsCut()
    {
        var apps = new List<InstalledApp> { App("qzx"), App("qzx a"), App("qzx bb"), App("qzx ccc"), App("qzx dddd"), App("qzx eeeee"), App("qzx ffffff") };

        var shown = await Shown("qzx", apps, [], Scores(("qzx ffffff", 9), ("qzx bb", 3)));

        Assert.Equal(["app:qzx", "app:qzx ffffff", "app:qzx bb", "app:qzx a", "app:qzx ccc", "web"], shown);
    }

    [Fact]
    public async Task QuickSearchPutsAUsedAppBeforeAnUnusedActionOfTheSameTier()
    {
        var shown = await Shown("qzx", [App("qzx app")], [], Scores(("qzx app", 2)), "qzx one", "qzx a longer space");

        Assert.Equal(["app:qzx app", Workspace(0), Workspace(1), "web"], shown);
    }

    [Fact]
    public async Task QuickSearchOrdersActionsByUseAndNeverAcrossTiers()
    {
        var shown = await Shown("qzx", [], [], Scores(("workspace:" + Id(1), 4), ("workspace:" + Id(3), 9)),
            "qzx one", "qzx a longer space", "qzx", "my qzx");

        // exact, then the two starts with the used one first; "my qzx" is used most and still comes after them, past the cut of three
        Assert.Equal([Workspace(2), Workspace(1), Workspace(0), "web"], shown);
    }

    [Fact]
    public async Task QuickSearchOrdersFilesByUseInsideTheirTier()
    {
        SearchWidget.Entry File(string name) => new(name, @"C:\qzx-test\" + name, false);

        var shown = await Shown("qzx", [], [File("qzx-a"), File("qzx-longer"), File("old qzx")],
            Scores((@"file:C:\qzx-test\qzx-longer", 2), (@"file:C:\qzx-test\old qzx", 9)));

        Assert.Equal([@"file:C:\qzx-test\qzx-longer", @"file:C:\qzx-test\qzx-a", @"file:C:\qzx-test\old qzx", "web"], shown);
    }

    [Fact]
    public void TheStartMenuOrdersByUseInsideATier()
    {
        StartMenuWindow.Entry Item(string name, string? id = null, string? usage = null) => new(name, () => { }, id, Usage: usage);
        var entries = new[] { Item("my qzx", "used.contains"), Item("qzx a", "a"), Item("qzx longer", usage: "action:x"), Item("qzx", "exact"), Item("other", "o") };

        var ranked = StartMenuWindow.Ranked(entries, "qzx", Scores(("used.contains", 50), ("action:x", 2)));

        Assert.Equal(["qzx", "qzx longer", "qzx a", "my qzx"], ranked.Select(e => e.Name));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OpeningAFileOrASettingsPageFromQuickSearchIsCounted(bool on)
    {
        AppUsage.Enabled = () => on;
        var file = Path.Combine(_folder, "qzx note.txt");
        File.WriteAllText(file, "");
        var tool = Path.Combine(Environment.SystemDirectory, "devmgmt.msc");

        QuickSearchHarness.Run(window =>
        {
            var launched = new List<string>();
            // The fade out is shared by the threads of the other window tests; leave the window as it is.
            typeof(OverlayWindow).GetField("_dismissing", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window, true);
            QuickSearchHarness.Set(window, "_launch", (Func<string, bool>)(target => { launched.Add(target); return true; }));
            QuickSearchHarness.Set(window, "_preview", (Action<string>)launched.Add);
            QuickSearchHarness.Set(window, "_apps", new List<InstalledApp>());
            QuickSearchHarness.Set(window, "_files", new List<SearchWidget.Entry> { new("qzx note.txt", file, false) });
            Open(window, "qzx", "file:");
            Open(window, "devmgmt.msc", "action:");
            Assert.Equal([file, tool], launched);
        });

        var scores = AppUsage.Scores();
        Assert.Equal(on ? 2 : 0, scores.GetValueOrDefault("file:" + file));
        Assert.Equal(on ? 2 : 0, scores.GetValueOrDefault("action:" + tool));

        static void Open(QuickSearchWindow window, string query, string prefix)
        {
            QuickSearchHarness.Box(window).Text = query;
            QuickSearchHarness.Pump(() => QuickSearchHarness.Field<string>(window, "_shownFor") == query && QuickSearchHarness.Field<bool>(window, "_complete"));
            var row = QuickSearchHarness.Field<ItemsControl>(window, "_list").Items.Cast<object>()
                .First(r => ((string)r.GetType().GetProperty("Id")!.GetValue(r)!).StartsWith(prefix, StringComparison.Ordinal));
            ((Action)row.GetType().GetProperty("Open")!.GetValue(row)!)();
        }
    }

    [Fact]
    public void TheSwitchIsOnUntilTurnedOffAndTheCountsAreNeverInABackup()
    {
        var store = new DockSettingsStore(Path.Combine(_folder, "feature-settings.json"));
        Assert.True(store.Load().Settings.UsageRanking?.Off != true);

        Assert.Null(store.Save(new DockSettings { UsageRanking = new UsageRankingSettings { Off = true } }));

        Assert.True(store.Load().Settings.UsageRanking!.Off);
        Assert.DoesNotContain("app-usage.json", SettingsBackup.Files);
    }

    [Fact]
    public void TheSettingsPlaceSwitchesAndClears() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        Assert.NotNull(FeaturePages.ById("UsageRanking")!.Builder);
        var switched = new List<bool>();
        var clears = 0;
        var panel = new StackPanel();

        var box = SettingsWindow.UsageRankingControls(panel, on: true, switched.Add, () => clears++);
        box.IsChecked = false;
        box.IsChecked = true;
        var clear = panel.Children.OfType<Button>().Single();
        clear.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));

        Assert.Equal([false, true], switched);
        Assert.Equal(1, clears);
        Assert.All(new System.Windows.Controls.Control[] { box, clear }, c => Assert.NotEmpty(System.Windows.Automation.AutomationProperties.GetName(c)));
    });

    private static InstalledApp App(string name) => new(name, name);
    private static string Id(int index) => new((char)('a' + index), 12);
    private static string Workspace(int index) => "action:" + Services.Workspaces.TargetFor(Id(index));
    private static Dictionary<string, double> Scores(params (string Id, double Score)[] scores) =>
        scores.ToDictionary(s => s.Id, s => s.Score, StringComparer.OrdinalIgnoreCase);

    private static async Task<List<string>> Shown(string query, List<InstalledApp> apps, List<SearchWidget.Entry> files,
        Dictionary<string, double> scores, params string[] workspaces)
    {
        var source = QuickSearchActions.WorkspaceSource;
        QuickSearchActions.WorkspaceSource = () => [.. workspaces.Select((name, i) => new Services.Workspace(Id(i), name))];
        try
        {
            QuickSnapshot? last = null;
            var engine = new QuickSearchEngine(new WebSource([]), new ActionSource(() => scores), new AppSource(() => apps, () => scores), new FileSource(() => files, () => scores));
            await engine.SearchAsync(query, found => last = found, default);
            return [.. last!.Results.Select(result => result.Id)];
        }
        finally { QuickSearchActions.WorkspaceSource = source; }
    }
}
