using System.IO;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

/// <summary>
/// The order of the Quick Search results: calculator, web keyword, then actions and apps mixed by how well the name matches
/// (at most 3 and 5), then files in what is left, the web search last, eight rows at most. Held before the search engine moved.
/// Fake workspaces stand in for the actions and a word no Windows page has ("qzx"), so the lists do not depend on this PC.
/// </summary>
[Collection("UiText")]
public class QuickSearchOrderTests
{
    [Fact]
    public void NothingTypedShowsNothing()
    {
        Assert.Empty(Shown("", [App("qzx")], []));
        Assert.Empty(Shown("   ", [App("qzx")], []));
    }

    [Theory]
    [InlineData("12*4+3", "51")]
    [InlineData("7,5+1", "8.5")]
    [InlineData("10÷4", "2.5")]
    public void ASumComesFirst(string query, string sum) => Assert.Equal(["math " + sum, "web"], Shown(query, [], []));

    [Theory]
    [InlineData("1/0")]
    [InlineData("1+")]
    public void ABrokenSumIsNoSum(string query) => Assert.Equal(["web"], Shown(query, [], []));

    [Fact]
    public void ActionsAndAppsMixByMatchThenActionsThenShorterName()
    {
        var shown = Shown("qzx",
            [App("one more qzx app"), App("qzx studio"), App("the qzx app"), App("qzx"), App("get qzx"), App("qzx pad"), App("other")],
            [],
            "my qzx space", "a very long qzx thing", "qzx zone", "qzx");

        Assert.Equal([
            Workspace(3), "app:qzx",                                  // exact name
            Workspace(2), "app:qzx pad", "app:qzx studio",            // starts with it
            Workspace(0), "app:get qzx",                              // holds it ("the qzx app" is the eighth row)
            "web"], shown);
    }

    [Fact]
    public void FilesFillWhatIsLeft()
    {
        var shown = Shown("qzx", [App("qzx")],
        [
            File("old qzx.txt"), File("another older qzx.txt"), File("qzx-notes.txt"), File("QZX.PDF"), File("qz.txt"),
            Link("helper qzx"), Link("qzx tool"), Link("qzx"), File("qzx")
        ]);

        Assert.Equal([
            "app:qzx",
            FileId("qzx tool.lnk"), FileId("helper qzx.lnk"),          // links to apps first, the one that starts with it before
            FileId("qzx"), FileId("QZX.PDF"), FileId("qzx-notes.txt"), // then names that start with it, shortest first
            FileId("old qzx.txt"),                                     // then the rest; the longer one has no row left
            "web"], shown);
    }

    [Fact]
    public void ALinkIsLeftOutOnlyWhenItsAppIsShown()
    {
        var shown = Shown("qzx",
            [App("qzx 1"), App("qzx 2"), App("qzx 3"), App("qzx 4"), App("qzx 5"), App("qzx six")],
            [Link("qzx 1"), Link("qzx six")]);

        Assert.Equal(["app:qzx 1", "app:qzx 2", "app:qzx 3", "app:qzx 4", "app:qzx 5", FileId("qzx six.lnk"), "web"], shown);
    }

    [Fact]
    public void AWebKeywordRowComesFirstAndTakesOneOfTheEightRows()
    {
        var shown = Shown("g qzx",
            [App("g qzx 1"), App("g qzx 2"), App("g qzx 3"), App("g qzx 4"), App("g qzx 5")],
            [File("g qzx.txt")],
            "g qzx a", "g qzx b", "g qzx c");

        Assert.Equal(["web:g", Workspace(0), Workspace(1), Workspace(2), "app:g qzx 1", "app:g qzx 2", "app:g qzx 3", "web"], shown);
    }

    [Fact]
    public void TheFirstFilesNotReadyIsSaidAboveTheWebRow() =>
        Assert.Equal(["app:qzx", "note", "web"], Shown("qzx", [App("qzx")], null));

    [Fact]
    public void AWindowsToolIsFoundByItsFileName() =>
        Assert.Equal(["action:" + Path.Combine(Environment.SystemDirectory, "devmgmt.msc"), "web"], Shown("devmgmt.msc", [], []));

    /// <summary>The Quick Search part of "--check" (Checks.QuickSearch.cs), which tests cannot start as a whole.</summary>
    [Fact]
    public void TheSelfCheckOfQuickSearchPasses() => Sta.Run(() =>
    {
        var log = new StringWriter();
        typeof(QuickSearchWindow).Assembly.GetType("Dockhaven.Checks")!
            .GetMethod("CheckQuickSearchActions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, [log]);
        Assert.StartsWith("PASS", log.ToString());
    });

    private static InstalledApp App(string name) => new(name, name);
    private static SearchWidget.Entry File(string name) => new(name, @"C:\qzx-test\" + name, false);
    private static SearchWidget.Entry Link(string name) => new(name, @"C:\qzx-test\" + name + ".lnk", true);
    private static string FileId(string file) => @"file:C:\qzx-test\" + file;
    private static string Workspace(int index) => "action:" + Services.Workspaces.TargetFor(WorkspaceId(index));
    private static string WorkspaceId(int index) => new((char)('a' + index), 12);

    /// <summary>What the list shows, top to bottom: each row's id (a sum with its value), "note" for the line under the rows.</summary>
    private static List<string> Shown(string query, List<InstalledApp> apps, List<SearchWidget.Entry>? files, params string[] workspaces)
    {
        var shown = new List<string>();
        QuickSearchHarness.Run(window =>
        {
            var source = QuickSearchActions.WorkspaceSource;
            QuickSearchActions.WorkspaceSource = () => [.. workspaces.Select((name, i) => new Services.Workspace(WorkspaceId(i), name))];
            try
            {
                QuickSearchHarness.Set(window, "_apps", apps);
                QuickSearchHarness.Set(window, "_files", files);
                QuickSearchHarness.Box(window).Text = query;
                QuickSearchHarness.Pump(() => QuickSearchHarness.Field<string>(window, "_shownFor") == query.Trim() && QuickSearchHarness.Field<bool>(window, "_complete"));
                if (query.Trim().Length == 0) QuickSearchHarness.Pump(() => !QuickSearchHarness.Field<DispatcherTimer>(window, "_debounce").IsEnabled);
                foreach (var row in QuickSearchHarness.Field<ItemsControl>(window, "_list").Items)
                {
                    var (id, title) = (Text(row, "Id"), Text(row, "Title"));
                    shown.Add(id.Length == 0 ? "note" : id == "math" ? "math " + title : id);
                }
            }
            finally { QuickSearchActions.WorkspaceSource = source; }
        });
        return shown;

        static string Text(object row, string property) => (string)row.GetType().GetProperty(property)!.GetValue(row)!;
    }
}
