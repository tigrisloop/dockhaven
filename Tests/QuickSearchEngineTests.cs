using System.IO;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

/// <summary>Quick Search asks its sources off the caller's thread, shows what is in, and drops a search that was overtaken.</summary>
[Collection("UiText")] // the names of the real actions follow the language
public class QuickSearchEngineTests
{
    [Fact]
    public async Task SourcesAreAskedOffTheCallersThreadAndTheCallerDoesNotWait()
    {
        using var gate = new ManualResetEventSlim();
        var askedOn = 0;
        var engine = new QuickSearchEngine(new Fake(_ => { askedOn = Environment.CurrentManagedThreadId; Assert.True(gate.Wait(5000)); return []; }));

        var caller = Environment.CurrentManagedThreadId;
        var search = engine.SearchAsync("a", _ => { }, CancellationToken.None);

        Assert.False(search.IsCompleted);
        gate.Set();
        await search;
        Assert.NotEqual(0, askedOn);
        Assert.NotEqual(caller, askedOn);
    }

    [Fact]
    public async Task ASlowSourceDoesNotHoldTheOthersBack()
    {
        using var gate = new ManualResetEventSlim();
        var shown = new List<QuickSnapshot>();
        var first = new TaskCompletionSource();
        var engine = new QuickSearchEngine(
            new Fake(_ => [File("fast")]),
            new Fake(_ => { Assert.True(gate.Wait(5000)); return [File("slow")]; }));

        var search = engine.SearchAsync("a", found => { shown.Add(found); first.TrySetResult(); }, CancellationToken.None);
        await first.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(shown[0].Complete);
        Assert.Equal(["fast"], shown[0].Results.Select(r => r.Title));

        gate.Set();
        await search;
        Assert.True(shown[^1].Complete);
        Assert.Equal(["fast", "slow"], shown[^1].Results.Select(r => r.Title));
    }

    [Fact]
    public async Task AnOvertakenSearchShowsNothingAndItsSourcesAreTold()
    {
        using var gate = new ManualResetEventSlim();
        using var cancel = new CancellationTokenSource();
        var told = false;
        var shown = 0;
        var engine = new QuickSearchEngine(new Fake(token => { Assert.True(gate.Wait(5000)); told = token.IsCancellationRequested; return []; }));

        var search = engine.SearchAsync("a", _ => shown++, cancel.Token);
        cancel.Cancel();
        gate.Set();
        await search;

        Assert.Equal(0, shown);
        SpinWait.SpinUntil(() => told, 5000);
        Assert.True(told);
    }

    [Fact]
    public async Task ASourceThatFailsCostsOnlyItsOwnRows()
    {
        QuickSnapshot? last = null;
        var engine = new QuickSearchEngine(new Fake(_ => throw new InvalidOperationException("broken")), new Fake(_ => [File("kept")]));

        await engine.SearchAsync("a", found => last = found, CancellationToken.None);

        Assert.True(last!.Complete);
        Assert.Equal(["kept"], last.Results.Select(r => r.Title));
    }

    [Fact]
    public async Task AFileListThatIsNotReadyIsReported()
    {
        QuickSnapshot? last = null;
        var engine = new QuickSearchEngine(new FileSource(() => null));

        await engine.SearchAsync("a", found => last = found, CancellationToken.None);

        Assert.True(last!.Indexing);
    }

    [Theory]
    [InlineData(@"C:\qzx-test\notes.txt", @"C:\qzx-test\notes.txt")]
    [InlineData(@"C:\qzx-test\app.lnk", @"C:\qzx-test\app.lnk")]
    [InlineData(@"C:\qzx-test\setup.exe", @"C:\qzx-test\setup.exe")]
    [InlineData(@"C:\qzx-test\run.bat", @"C:\qzx-test\")]          // a script: only the folder it is in
    [InlineData(@"C:\qzx-test\install.ps1 ", @"C:\qzx-test\")]
    [InlineData(@"C:\qzx-test\package.msi", @"C:\qzx-test\")]
    [InlineData(@"C:\run.cmd", @"C:\")]
    [InlineData(@"\\example.invalid\share\notes.txt", @"\\example.invalid\share\")]
    public void AFileResultOpensOnlyWhatALaunchIsAllowedFor(string path, string opened) => Assert.Equal(opened, FileSource.Opens(path));

    [Fact]
    public void AFolderWithAScriptLikeNameStillOpens()
    {
        var root = Directory.CreateTempSubdirectory("dh-qs-");
        try
        {
            var folder = root.CreateSubdirectory("node.js").FullName;
            Assert.Equal(folder + @"\", FileSource.Opens(folder));
        }
        finally { root.Delete(true); }
    }

    /// <summary>
    /// Everything the real actions read (the app's workspaces, the settings, tools, commands and Dockhaven's own pages, with their
    /// names) is read off the UI thread: nothing of it belongs to that thread.
    /// </summary>
    [Fact]
    public async Task TheRealActionsAreReadOffTheUiThread()
    {
        Sta.Run(() => TestApplication.Ensure());
        QuickSnapshot? last = null;
        await new QuickSearchEngine(new ActionSource()).SearchAsync("devmgmt.msc", found => last = found, CancellationToken.None);
        Assert.Equal(["action:" + Path.Combine(Environment.SystemDirectory, "devmgmt.msc")], last!.Results.Select(r => r.Id));

        var compare = System.Globalization.CultureInfo.InvariantCulture.CompareInfo;
        Assert.NotEmpty(await Task.Run(() => FeaturePages.Find("hot corner", compare, _ => true).ToList()));
        Assert.Null(await Record.ExceptionAsync(() => Task.Run(() => FeaturePages.Find("اختصار", compare).ToList())));
    }

    private static FileResult File(string name) => new(new SearchWidget.Entry(name, @"C:\qzx-test\" + name, false));

    private sealed class Fake(Func<CancellationToken, IReadOnlyList<QuickResult>?> find) : IQuickSource
    {
        public IReadOnlyList<QuickResult>? Find(string query, CancellationToken cancel) => find(cancel);
    }
}
