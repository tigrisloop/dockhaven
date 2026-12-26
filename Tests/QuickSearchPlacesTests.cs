using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

/// <summary>
/// Who gets the seven places above the web search: sums, keywords, commands and apps as ever; then files by how well the name
/// matches, whichever source found them, with up to two places for files found by what is in them. A picked row stays.
/// </summary>
public class QuickSearchPlacesTests
{
    private sealed class Index(Func<string, string[]> answer) : IIndexConnection
    {
        public IEnumerable<string> Read(string query) => answer(query);
        public void Dispose() { }
    }

    private sealed class Given(params QuickResult[] rows) : IQuickSource
    {
        public IReadOnlyList<QuickResult> Find(string query, CancellationToken cancel) => rows;
    }

    private static SearchWidget.Entry File(string name) => new(name, @"C:\qzx\" + name, false);

    private static async Task<QuickSnapshot> Search(string typed, params IQuickSource[] sources)
    {
        QuickSnapshot? last = null;
        await new QuickSearchEngine([.. sources, new WebSource([])]).SearchAsync(typed, found => last = found, CancellationToken.None);
        return last!;
    }

    private static string[] Titles(QuickSnapshot found) => [.. found.Results.SkipLast(1).Select(r => r.Title)];

    /// <summary>A source that only finds the middle of names must not push out another source's better match.</summary>
    [Fact]
    public async Task TheBestNameMatchComesFirstWhicheverSourceFoundIt()
    {
        var middles = Enumerable.Range(0, 16).Select(i => File($"allocation{i:00}.txt")).ToList();
        using var index = new WindowsSearchIndex(() => new Index(_ => ["file:C:/qzx/cat.jpg"]));

        var found = await Search("cat", new FileSource(() => middles), new WindowsSearchSource(() => index, new(), contents: false));

        Assert.Equal("cat.jpg", found.Results[0].Title);
        Assert.Equal(8, found.Results.Count);
    }

    [Fact]
    public async Task UseAndThenTheSourceOrderBreakATie()
    {
        using var index = new WindowsSearchIndex(() => new Index(_ => ["file:C:/qzx/qzx used.txt", "file:C:/qzx/qzx index.txt"]));
        var scores = new Dictionary<string, double> { [AppUsage.FileKey(@"C:\qzx\qzx used.txt")] = 3 };

        var found = await Search("qzx", new FileSource(() => [File("qzx list.txt")], () => scores),
            new WindowsSearchSource(() => index, new(), contents: false, () => scores));

        Assert.Equal(["qzx used.txt", "qzx list.txt", "qzx index.txt"], Titles(found));
    }

    [Theory]
    [InlineData(8, 3, 5, 2)]    // two places for contents however many names there are
    [InlineData(8, 1, 6, 1)]
    [InlineData(1, 8, 1, 6)]    // and what names leave
    [InlineData(0, 8, 0, 7)]
    public async Task ContentMatchesHaveUpToTwoPlacesOfTheirOwn(int names, int contents, int namesShown, int contentsShown)
    {
        var files = Enumerable.Range(0, names).Select(i => File($"invoice{i}.txt")).ToList();
        using var index = new WindowsSearchIndex(() => new Index(_ => [.. Enumerable.Range(0, contents).Select(i => $"file:C:/qzx/contract{i}.docx")]));

        var found = await Search("invoice", new FileSource(() => files), new WindowsSearchSource(() => index, new(), contents: true));

        Assert.Equal([.. Enumerable.Range(0, namesShown).Select(i => $"invoice{i}.txt"), .. Enumerable.Range(0, contentsShown).Select(i => $"contract{i}.docx")],
            Titles(found));
    }

    /// <summary>With one place left the name keeps it.</summary>
    [Fact]
    public async Task TheOnlyPlaceForFilesGoesToAName()
    {
        QuickResult[] apps = [.. Enumerable.Range(0, 6).Select(i => new AppResult(new InstalledApp("app " + i, "app " + i), 2))];
        using var index = new WindowsSearchIndex(() => new Index(_ => ["file:C:/qzx/contract.docx"]));

        var found = await Search("qzx", new Given(apps), new FileSource(() => [File("qzx.txt")]), new WindowsSearchSource(() => index, new(), contents: true));

        Assert.Equal("qzx.txt", Titles(found)[^1]);
        Assert.DoesNotContain("contract.docx", Titles(found));
    }

    /// <summary>A link of the Start menu stands for an app: once, without ".lnk", and no uninstaller.</summary>
    [Theory]
    [InlineData(Environment.SpecialFolder.StartMenu)]
    [InlineData(Environment.SpecialFolder.CommonStartMenu)]
    public void AStartMenuLinkFromAnIndexIsAnApp(Environment.SpecialFolder menu)
    {
        var programs = Environment.GetFolderPath(menu) + @"\Programs\qzx\";

        var rows = WindowsSearchSource.Rows([programs + "Visual qzx Code.lnk", programs + "Uninstall qzx.lnk", @"C:\qzx\qzx plain.lnk"],
            "qzx", new(), null).Cast<FileResult>().ToList();

        Assert.Equal([("Visual qzx Code", true), ("qzx plain.lnk", false)], rows.Select(r => (r.File.Name, r.File.IsApp)));
    }

    [Fact]
    public async Task TheSameAppFromTwoStartMenusIsOneRow()
    {
        string Link(Environment.SpecialFolder menu) => "file:" + Environment.GetFolderPath(menu).Replace('\\', '/') + "/Programs/qzx.lnk";
        using var index = new WindowsSearchIndex(() => new Index(_ => [Link(Environment.SpecialFolder.StartMenu), Link(Environment.SpecialFolder.CommonStartMenu)]));

        var found = await Search("qzx", new WindowsSearchSource(() => index, new(), contents: false));

        Assert.Equal(["qzx"], Titles(found));
    }

    /// <summary>A search service that hangs is said like one that is off.</summary>
    [Fact]
    public async Task AnIndexThatIsTooSlowIsSaid()
    {
        using var stuck = new ManualResetEventSlim();
        using var index = new WindowsSearchIndex(() => new Index(_ => { stuck.Wait(5000); return []; }));
        var patience = TimeSpan.FromMilliseconds(50);

        var found = await Search("qzx", new WindowsSearchSource(() => index, new(), contents: false, patience: patience),
            new WindowsSearchSource(() => index, new(), contents: true, patience: patience));
        stuck.Set();

        Assert.Equal(["web", "indexoff"], found.Results.Select(r => r.Id));
    }
}
