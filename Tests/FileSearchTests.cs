using System.IO;
using System.Windows.Controls;
using System.Windows.Input;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>
/// File search on the Windows index. The provider takes no parameters, so what the person types is hostile input to the query
/// language: these tests are the proof that nothing of it can leave its place in the query.
/// </summary>
public class FileSearchQueryTests
{
    [Theory]
    [InlineData("report", "'\"report*\"'")]
    [InlineData("annual  report", "'\"annual*\" AND \"report*\"'")]
    [InlineData("report.final_v2-old", "'\"report*\" AND \"final*\" AND \"v2*\" AND \"old*\"'")]
    [InlineData("it's", "'\"it''s*\"'")]                                              // a quote inside a word is doubled
    [InlineData("say \"hi\" ' there", "'\"say*\" AND \"hi*\" AND \"there*\"'")]          // a double quote would close the phrase
    [InlineData("x'; DELETE", "'\"x*\" AND \"DELETE*\"'")]
    [InlineData("100%_[ab]*?", "'\"100*\" AND \"ab*\"'")]                              // wildcards of LIKE and CONTAINS
    [InlineData("ab) OR (\"cd", "'\"ab*\" AND \"OR*\" AND \"cd*\"'")]                      // brackets and words of CONTAINS
    [InlineData("ab\0cd\r\n\tef\u200Fgh", "'\"ab*\" AND \"cd*\" AND \"ef*\" AND \"gh*\"'")]    // control and direction characters
    [InlineData("İstanbul şehir", "'\"İstanbul*\" AND \"şehir*\"'")]
    [InlineData("تَقرير ٢٠٢٦", "'\"تَقرير*\" AND \"٢٠٢٦*\"'")]
    [InlineData("\U00020000\U00020001 \U0001F600", "'\"\U00020000\U00020001*\"'")]        // letters beyond the first plane stay whole
    public void TheTypedTextBecomesWordsInsideOneLiteral(string typed, string literal) =>
        Assert.Equal(literal, WindowsSearchIndex.Condition(typed));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a")]                 // one letter would ask for half the disk
    [InlineData("a b")]               // two single letters took 300 ms here
    [InlineData("%%")]
    [InlineData("-- ..")]             // punctuation only makes the provider fail
    [InlineData("\"\"''")]
    public void NothingToSearchForGivesNoQuery(string typed)
    {
        Assert.Null(WindowsSearchIndex.Condition(typed));
        Assert.Null(WindowsSearchIndex.NameQuery(typed, []));
        Assert.Null(WindowsSearchIndex.ContentQuery(typed, []));
    }

    [Fact]
    public void VeryLongTextIsCut()
    {
        Assert.Equal("'\"" + new string('q', 64) + "*\"'", WindowsSearchIndex.Condition(new string('q', 100_000)));
        var many = WindowsSearchIndex.Condition(string.Join(' ', Enumerable.Range(10, 500).Select(i => "w" + i)))!;
        Assert.Equal(8, many.Split(" AND ").Length);
        Assert.EndsWith("*\"'", many);
    }

    [Fact]
    public void EveryCharacterStaysInsideItsQuotes()
    {
        // Every character of the first plane, alone and between letters: the quotes of the literal always pair up.
        for (var c = 1; c < 0xFFFF; c++)
        {
            if (char.IsSurrogate((char)c)) continue;
            var literal = WindowsSearchIndex.Condition("ab" + (char)c + "cd")!;
            Assert.Matches("^'(\"([^\"'*%()\\[\\]\\p{Cc}]|'')+\\*\"( AND )?)+'$", literal);
        }
    }

    [Fact]
    public void NamesAndContentsAreAskedOfTheFilesOfTheIndexOnly()
    {
        Assert.Equal("SELECT TOP 50 System.ItemUrl FROM SystemIndex WHERE SCOPE='file:' " +
            "AND CONTAINS(System.FileName,'\"qzx*\"') ORDER BY System.DateModified DESC", WindowsSearchIndex.NameQuery("qzx", []));
        Assert.Equal("SELECT TOP 16 System.ItemUrl FROM SystemIndex WHERE SCOPE='file:' " +
            "AND CONTAINS(System.Search.Contents,'\"qzx*\"') ORDER BY System.DateModified DESC", WindowsSearchIndex.ContentQuery("qzx", []));
    }

    [Fact]
    public void AnExcludedFolderIsLeftOutByTheQueryWithItsNameEscaped()
    {
        var query = WindowsSearchIndex.NameQuery("qzx", [@"C:\Users\qzx\Bob's ""own""", "D:\\", "E:\\a\nb"])!;

        Assert.Contains(" AND NOT SCOPE='file:C:/Users/qzx/Bob''s \"own\"'", query);
        Assert.Contains(" AND NOT SCOPE='file:D:/'", query);
        Assert.Contains(" AND NOT SCOPE='file:E:/ab'", query);
        Assert.Contains("NOT SCOPE", WindowsSearchIndex.ContentQuery("qzx", [@"C:\private"]));
    }

    /// <summary>The provider fails on a very long query (100 excluded folders did, here): it gets the first ones, and the rest is filtered after.</summary>
    [Fact]
    public void ALongListOfExcludedFoldersDoesNotMakeTheQueryTooLong()
    {
        var many = WindowsSearchIndex.NameQuery("qzx", [.. Enumerable.Range(0, 100).Select(i => @"C:\qzx\" + i)])!;
        Assert.Equal(30, many.Split("NOT SCOPE").Length - 1);

        var deep = WindowsSearchIndex.NameQuery("qzx", [.. Enumerable.Range(0, 30).Select(i => @"C:\" + new string('d', 500) + i)])!;
        Assert.InRange(deep.Length, 1, 4000);
    }
}

public class FileSearchSettingsTests
{
    [Fact]
    public void WindowsSearchIsOnUntilTurnedOffAndNothingIsExcludedAtFirst()
    {
        var settings = new FileSearchSettings();

        Assert.False(settings.Off);
        Assert.False(settings.EverythingOff);
        Assert.Empty(settings.ExcludedFolders);
        Assert.False(settings.Excludes(@"C:\qzx\a.txt"));
    }

    [Theory]
    [InlineData(@"C:\qzx\Private", true)]
    [InlineData(@"c:\QZX\private\deep\a.txt", true)]
    [InlineData(@"C:\qzx\Private2\a.txt", false)]        // a folder, not a beginning of a name
    [InlineData(@"C:\qzx\a.txt", false)]
    [InlineData(@"D:\anything", true)]
    public void AnExcludedFolderCoversWhatIsInIt(string path, bool excluded) =>
        Assert.Equal(excluded, new FileSearchSettings { ExcludedFolders = [@"C:\qzx\Private", "D:\\"] }.Excludes(path));

    [Fact]
    public void CleanKeepsFullFolderPathsOnce()
    {
        var cleaned = new FileSearchSettings
        {
            ExcludedFolders = [@"C:\qzx\a\", "C:/qzx/a", @"C:\qzx\b\..\c", null!, "", "relative", @"\rooted", "C:\\bad\0name", @"C:\" + new string('x', 2000), @"\\server\share\f", "D:\\"]
        }.Clean();

        Assert.Equal([@"C:\qzx\a", @"C:\qzx\c", @"\\server\share\f", "D:\\"], cleaned.ExcludedFolders);
        Assert.Equal(100, new FileSearchSettings { ExcludedFolders = [.. Enumerable.Range(0, 500).Select(i => @"C:\qzx\" + i)] }.Clean().ExcludedFolders.Count);
        Assert.Empty(new FileSearchSettings { ExcludedFolders = null! }.Clean().ExcludedFolders);
    }

    /// <summary>Records are compared by value, a list inside by reference: an unchanged record must stay itself.</summary>
    [Fact]
    public void CleanOfACleanRecordChangesNothing()
    {
        var settings = new FileSearchSettings { ExcludedFolders = [@"C:\qzx\a"] };

        Assert.Same(settings, settings.Clean());
    }

    [Fact]
    public void TheSettingsAreKeptAndAnOldFileLoads()
    {
        var folder = Directory.CreateTempSubdirectory("dh-fs-");
        try
        {
            var path = Path.Combine(folder.FullName, "feature-settings.json");
            var store = new DockSettingsStore(path);
            Assert.Null(store.Load().Settings.FileSearch);
            Assert.Null(store.Save(new DockSettings { FileSearch = new() { Off = true, EverythingOff = true, ExcludedFolders = [@"C:\qzx\a"] } }));
            var loaded = store.Load().Settings.FileSearch!;
            Assert.True(loaded.Off);
            Assert.True(loaded.EverythingOff);
            Assert.Equal([@"C:\qzx\a"], loaded.ExcludedFolders);

            File.WriteAllText(path, """{"FileSearch":{"ExcludedFolders":null}}""");
            Assert.Empty(store.Load().Settings.FileSearch!.ExcludedFolders);
        }
        finally { folder.Delete(true); }
    }

    /// <summary>Folder names are private: a backup does not carry them, and restoring one keeps this PC's list.</summary>
    [Fact]
    public void ExcludedFoldersStayOnThisPc()
    {
        var root = Directory.CreateTempSubdirectory("dh-fs-");
        try
        {
            var mine = root.CreateSubdirectory("mine").FullName;
            var store = new DockSettingsStore(Path.Combine(mine, "feature-settings.json"));
            Assert.Null(store.Save(new DockSettings { FileSearch = new() { Off = true, ExcludedFolders = [@"C:\qzx\secretfolder"] } }));
            var zip = Path.Combine(root.FullName, "backup.zip");

            SettingsBackup.Export(mine, zip);
            using (var archive = System.IO.Compression.ZipFile.OpenRead(zip))
            using (var reader = new StreamReader(archive.GetEntry("feature-settings.json")!.Open()))
                Assert.DoesNotContain("secretfolder", reader.ReadToEnd());

            SettingsBackup.Import(mine, zip);
            var restored = store.Load().Settings.FileSearch!;
            Assert.True(restored.Off);
            Assert.Equal([@"C:\qzx\secretfolder"], restored.ExcludedFolders);
        }
        finally { root.Delete(true); }
    }
}

/// <summary>The one thread that talks to the index, and what Quick Search shows of its answers.</summary>
public class FileSearchIndexTests
{
    /// <summary>Stands for the provider: records what it was asked and on which thread, and answers with these item URLs.</summary>
    private sealed class Fake(Func<string, IEnumerable<string>> answer) : IIndexConnection
    {
        internal readonly List<string> Asked = [];
        internal readonly HashSet<int> Threads = [];
        internal int Closed;

        public IEnumerable<string> Read(string query)
        {
            lock (Asked) { Asked.Add(query); Threads.Add(Environment.CurrentManagedThreadId); }
            return answer(query);
        }

        public void Dispose() => Closed++;
    }

    private static string[] Contents(string query) => query.Contains("System.Search.Contents") ? ["file:C:/qzx/inside.txt", "file:C:/qzx/qzx note.txt"] : [];
    private static string[] Names(string query) => query.Contains("System.FileName")
        ? ["file:C:/qzx/old qzx.txt", "file:C:/qzx/qzx note.txt", "file:C:/qzx/private/qzx secret.txt", "mapi://qzx/mail"] : Contents(query);

    private static async Task<QuickSnapshot> Search(string typed, params IQuickSource[] sources)
    {
        QuickSnapshot? last = null;
        await new QuickSearchEngine(sources).SearchAsync(typed, found => last = found, CancellationToken.None);
        return last!;
    }

    private static IQuickSource[] Sources(WindowsSearchIndex index, FileSearchSettings? settings = null) =>
        [new WindowsSearchSource(() => index, settings ?? new(), contents: false), new WindowsSearchSource(() => index, settings ?? new(), contents: true),
         new WebSource([])];

    [Fact]
    public async Task NamesComeFirstThenContentsAndEveryFileOnce()
    {
        var fake = new Fake(Names);
        using var index = new WindowsSearchIndex(() => fake);

        var found = await Search("qzx", Sources(index, new() { ExcludedFolders = [@"C:\qzx\private"] }));

        // The name that starts with the typed text first; the excluded folder and what is not a file are not there.
        Assert.Equal([@"file:C:\qzx\qzx note.txt", @"file:C:\qzx\old qzx.txt", @"file:C:\qzx\inside.txt", "web"], found.Results.Select(r => r.Id));
        Assert.Equal(2, fake.Asked.Count);
        Assert.Contains("System.FileName", fake.Asked[0]);                  // names are asked first
        Assert.NotEqual(Environment.CurrentManagedThreadId, Assert.Single(fake.Threads));
    }

    /// <summary>A Start menu link whose app is shown is left out; the index knows the same link and must not bring it back.</summary>
    [Fact]
    public async Task TheLinkOfAShownAppDoesNotComeBackFromTheIndex()
    {
        var links = new List<Widgets.SearchWidget.Entry> { new("qzx", @"C:\qzx\qzx.lnk", true) };
        var apps = new List<InstalledApp> { new("qzx", "qzx") };
        using var index = new WindowsSearchIndex(() => new Fake(_ => ["file:C:/qzx/qzx.lnk"]));

        var found = await Search("qzx", new AppSource(() => apps), new FileSource(() => links), new WindowsSearchSource(() => index, new(), contents: false));

        Assert.Equal(["app:qzx"], found.Results.Select(r => r.Id));
    }

    [Fact]
    public async Task SwitchedOffNothingIsAsked()
    {
        var opened = 0;
        using var index = new WindowsSearchIndex(() => { opened++; return new Fake(Names); });

        var found = await Search("qzx", Sources(index, new() { Off = true }));

        Assert.Equal(["web"], found.Results.Select(r => r.Id));
        Assert.Equal(0, opened);
    }

    [Fact]
    public async Task NothingToSearchForAsksNothing()
    {
        var opened = 0;
        using var index = new WindowsSearchIndex(() => { opened++; return new Fake(Names); });

        await Search("a", Sources(index));

        Assert.Equal(0, opened);
    }

    /// <summary>With no index one row says so, last, so that Enter still does what it did: here the web search.</summary>
    [Fact]
    public async Task AnIndexThatDoesNotAnswerIsSaidOnceAtTheEnd()
    {
        using var index = new WindowsSearchIndex(() => throw new System.Runtime.InteropServices.COMException("off", unchecked((int)0x80040154)));

        var found = await Search("qzx", Sources(index));

        Assert.Equal(["web", "indexoff"], found.Results.Select(r => r.Id));
    }

    [Fact]
    public async Task AReplacedQueryIsNotRunAndARunningOneStopsAtTheNextRow()
    {
        using var reading = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        var rows = 0;
        IEnumerable<string> Slow()
        {
            for (var i = 0; i < 100; i++)
            {
                rows++;
                reading.Set();
                Assert.True(go.Wait(5000));
                yield return "file:C:/qzx/" + i;
            }
        }
        var fake = new Fake(query => query.Contains("first") ? Slow() : ["file:C:/qzx/second"]);
        using var index = new WindowsSearchIndex(() => fake);
        using var first = new CancellationTokenSource();

        var (names, contents) = index.Ask("first", [], first.Token);
        Assert.True(reading.Wait(5000));
        first.Cancel();                                                     // the next key
        var (second, _) = index.Ask("second", [], CancellationToken.None);
        go.Set();

        Assert.Equal([@"C:\qzx\second"], await second);
        Assert.Equal(1, rows);                                              // stopped after the row it was at
        Assert.Empty((await names)!);
        Assert.Empty((await contents)!);
        Assert.DoesNotContain(fake.Asked, query => query.Contains("first") && query.Contains("System.Search.Contents"));
    }

    [Fact]
    public async Task ClosingEndsTheConnectionAndLaterQuestionsAreEmpty()
    {
        var fake = new Fake(Names);
        var index = new WindowsSearchIndex(() => fake);
        await index.Ask("qzx", [], CancellationToken.None).Names;

        index.Dispose();

        Assert.Empty((await index.Ask("other", [], CancellationToken.None).Names)!);
        Assert.True(SpinWait.SpinUntil(() => fake.Closed == 1, 5000));
    }

    [Fact]
    public async Task ExcludedFoldersHoldForTheUsualFoldersToo()
    {
        var files = new List<Widgets.SearchWidget.Entry> { new("qzx a.txt", @"C:\qzx\a.txt", false), new("qzx b.txt", @"C:\qzx\private\b.txt", false) };
        var settings = new FileSearchSettings { ExcludedFolders = [@"C:\qzx\private"] };

        var found = await Search("qzx", new FileSource(() => files, excluded: settings.Excludes));

        Assert.Equal(["qzx a.txt"], found.Results.Select(r => r.Title));
    }
}

/// <summary>Opening rules: a file is shown in the preview first; Ctrl+Enter opens its app; what may not be launched offers its folder only.</summary>
[Collection("UiText")]
public class FileSearchOpeningTests
{
    private static void Run(string path, Action<QuickSearchWindow, List<string>, List<string>> body) => QuickSearchHarness.Run(window =>
    {
        var launched = new List<string>();
        var previewed = new List<string>();
        typeof(OverlayWindow).GetField("_dismissing", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window, true);
        var files = new List<Widgets.SearchWidget.Entry> { new(Path.GetFileName(path), path, path.EndsWith(".lnk", StringComparison.Ordinal)) };
        QuickSearchHarness.Set(window, "_engine", new QuickSearchEngine(new FileSource(() => files)));
        QuickSearchHarness.Set(window, "_launch", (Func<string, bool>)(target => { launched.Add(target); return true; }));
        QuickSearchHarness.Set(window, "_preview", (Action<string>)previewed.Add);
        QuickSearchHarness.Box(window).Text = "qzx";
        QuickSearchHarness.Pump(() => QuickSearchHarness.Field<string>(window, "_shownFor") == "qzx" && QuickSearchHarness.Field<bool>(window, "_complete"));
        body(window, launched, previewed);
    });

    private static void Press(QuickSearchWindow window, Key key) =>
        typeof(QuickSearchWindow).GetMethod("Press", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, [key]);

    private static string[] Menu(QuickSearchWindow window)
    {
        var row = QuickSearchHarness.Field<ItemsControl>(window, "_list").Items[0]!;
        var actions = ((string Name, Action Run)[])row.GetType().GetProperty("Menu")!.GetValue(row)!;
        return [.. actions.Select(action => action.Name)];
    }

    [Fact]
    public void EnterShowsThePreviewAndCtrlEnterOpensTheApp() => Run(@"C:\qzx-test\qzx.txt", (window, launched, previewed) =>
    {
        Press(window, Key.Enter);
        Assert.Equal([@"C:\qzx-test\qzx.txt"], previewed);
        Assert.Empty(launched);

        Press(window, Key.LineFeed);                     // what Ctrl+Enter presses
        Assert.Equal([@"C:\qzx-test\qzx.txt"], launched);
        Assert.Single(previewed);
        Assert.Equal(["Open", "Pin to dock", UiText.Get("QuickSearchShelfPin"), "Open file location"], Menu(window));
    });

    [Theory]
    [InlineData(@"C:\qzx-test\qzx.bat", @"C:\qzx-test\")]
    [InlineData(@"\\example.invalid\share\qzx.txt", @"\\example.invalid\share\")]
    public void ARefusedFileOffersItsFolderOnly(string path, string folder) => Run(path, (window, launched, previewed) =>
    {
        Assert.Equal(["Open file location"], Menu(window));
        Press(window, Key.LineFeed);
        Assert.Equal([folder], launched);
    });

    [Fact]
    public void AnAppOpensAtOnce() => Run(@"C:\qzx-test\qzx.lnk", (window, launched, previewed) =>
    {
        Press(window, Key.Enter);
        Assert.Equal([@"C:\qzx-test\qzx.lnk"], launched);
        Assert.Empty(previewed);
    });

    [Fact]
    public void AFolderOpensAtOnce()
    {
        var folder = Directory.CreateTempSubdirectory("qzx-");
        try
        {
            Run(folder.FullName, (window, launched, previewed) =>
            {
                Press(window, Key.Enter);
                Assert.Equal([folder.FullName + @"\"], launched);
                Assert.Empty(previewed);
            });
        }
        finally { folder.Delete(true); }
    }

    /// <summary>A row that has the keyboard itself (Tab, a screen reader) takes Ctrl+Enter as the box does.</summary>
    [Fact]
    public void CtrlEnterOnAFocusedRowOpensTheApp() => Run(@"C:\qzx-test\qzx.txt", (window, launched, previewed) =>
    {
        var row = QuickSearchHarness.Field<ItemsControl>(window, "_list").Items[0]!;
        var view = (System.Windows.FrameworkElement)typeof(QuickSearchWindow).GetMethod("View",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, [row])!;
        using var source = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("qzx") { WindowStyle = 0 });
        bool Down(ModifierKeys modifiers)
        {
            QuickSearchHarness.Set(window, "_modifiers", (Func<ModifierKeys>)(() => modifiers));
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter) { RoutedEvent = System.Windows.UIElement.PreviewKeyDownEvent };
            view.RaiseEvent(key);
            return key.Handled;
        }

        Assert.False(Down(ModifierKeys.None));           // plain Enter stays what it was
        Assert.True(Down(ModifierKeys.Control));
        Assert.Equal([@"C:\qzx-test\qzx.txt"], launched);
        Assert.Empty(previewed);
    });

    /// <summary>A junction can lead into an excluded folder, and only the text of a path is compared: it is listed, not walked into.</summary>
    [Fact]
    public void TheUsualFoldersAreNotReadThroughAJunction()
    {
        var root = Directory.CreateTempSubdirectory("qzx-root-");
        var outside = Directory.CreateTempSubdirectory("qzx-out-");
        var link = Path.Combine(root.FullName, "qzx-link");
        try
        {
            File.WriteAllText(Path.Combine(outside.FullName, "qzx-secret.txt"), "");
            var plain = root.CreateSubdirectory("plain").FullName;
            File.WriteAllText(Path.Combine(plain, "qzx.txt"), "");
            using (var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec")!,
                $"/c mklink /J \"{link}\" \"{outside.FullName}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!) mklink.WaitForExit(10000);
            Assert.True(File.Exists(Path.Combine(link, "qzx-secret.txt")));

            var found = Widgets.SearchWidget.Enumerate(root.FullName, "*", 7, CancellationToken.None).ToList();

            Assert.Equal([plain, Path.Combine(plain, "qzx.txt"), link], found.Order(StringComparer.OrdinalIgnoreCase));
            Assert.Equal([Path.Combine(plain, "qzx.txt")], Widgets.SearchWidget.Enumerate(root.FullName, "*.txt", 7, CancellationToken.None));
        }
        finally
        {
            if (Directory.Exists(link)) Directory.Delete(link);     // the junction only
            root.Delete(true);
            outside.Delete(true);
        }
    }

    /// <summary>Everything also lists shares and cloud folders: a row must not read them just to draw its picture.</summary>
    [Fact]
    public void AFileWhoseBytesAreElsewhereGetsAPlainPicture()
    {
        var folder = Directory.CreateTempSubdirectory("qzx-");
        try
        {
            var path = Path.Combine(folder.FullName, "qzx.txt");
            File.WriteAllText(path, "qzx");
            File.SetAttributes(path, FileAttributes.Offline);
            Run(path, (window, launched, previewed) =>
            {
                var row = QuickSearchHarness.Field<ItemsControl>(window, "_list").Items[0]!;
                var icon = (Func<System.Windows.FrameworkElement>)row.GetType().GetProperty("Icon")!.GetValue(row)!;
                Assert.IsNotType<Image>(icon());
            });
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void WithNoIndexTheRowOpensTheIndexingSettings() => QuickSearchHarness.Run(window =>
    {
        var opened = 0;
        typeof(OverlayWindow).GetField("_dismissing", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window, true);
        using var index = new WindowsSearchIndex(() => throw new System.Runtime.InteropServices.COMException("off"));
        QuickSearchHarness.Set(window, "_engine", new QuickSearchEngine(new WindowsSearchSource(() => index, new(), contents: false)));
        QuickSearchHarness.Set(window, "_indexSettings", (Action)(() => opened++));
        QuickSearchHarness.Box(window).Text = "qzx";
        Press(window, Key.Enter);
        QuickSearchHarness.Pump(() => opened == 1);
    });

    [Fact]
    public void ThePreviewOffersTheAppAndTheFolderOfAFileItMayLaunch()
    {
        var launched = new List<string>();
        var actions = QuickSearchWindow.FileActions(@"C:\qzx-test\qzx.txt", launched.Add);
        foreach (var action in actions) action.Run();

        Assert.Equal([@"C:\qzx-test\qzx.txt", @"C:\qzx-test\"], launched);
        Assert.Single(QuickSearchWindow.FileActions(@"C:\qzx-test\qzx.ps1", launched.Add));
        Assert.Single(QuickSearchWindow.FileActions(@"\\example.invalid\share\qzx.txt", launched.Add));
    }

    [Fact]
    public void ThePreviewShowsThoseActionsAsButtons() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var run = 0;
        var window = new Files.FilePreviewWindow(null, [@"C:\qzx-test\qzx.txt"], actions: [("Open qzx", () => run++), ("Its folder", () => { })]);

        var buttons = Buttons((System.Windows.DependencyObject)window.Content).Where(b => b.Content is "Open qzx" or "Its folder").ToList();
        Assert.Equal(["Open qzx", "Its folder"], buttons.Select(b => b.Content));
        Assert.Equal("Open qzx", System.Windows.Automation.AutomationProperties.GetName(buttons[0]));
        buttons[0].RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal(1, run);
    });

    private static IEnumerable<Button> Buttons(System.Windows.DependencyObject root) =>
        System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>()
            .SelectMany(child => child is Button button ? [button] : Buttons(child));
}

[Collection("UiText")]
public class FileSearchSettingsPanelTests
{
    [Fact]
    public void ThePlaceSwitchesAddsRemovesAndOpensTheIndexingSettings() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        Assert.NotNull(FeaturePages.ById("FileSearch")!.Builder);
        var saved = new FileSearchSettings { ExcludedFolders = [@"C:\qzx\a"] };
        var indexing = 0;
        var panel = new StackPanel();
        var refresh = SettingsWindow.FileSearchControls(panel, () => saved, change => saved = change(saved),
            () => @"C:\qzx\b\", () => indexing++, new FileNameIndex(Path.Combine(Path.GetTempPath(), "qzx-none", "file-name-index.bin")));
        var all = Descendants(panel).ToList();
        var boxes = all.OfType<CheckBox>().ToList();
        var box = boxes[0];
        var everything = boxes[1];
        var list = all.OfType<ListBox>().Single();
        var buttons = all.OfType<Button>().ToList();
        void Click(Button button) => button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

        Assert.True(box.IsChecked);
        Assert.Equal([@"C:\qzx\a"], list.Items.Cast<string>());
        Assert.All(new System.Windows.FrameworkElement[] { box, everything, list }.Concat(buttons),
            control => Assert.NotEqual("", System.Windows.Automation.AutomationProperties.GetName(control)));

        box.IsChecked = false;
        Assert.True(saved.Off);
        Assert.True(everything.IsChecked);
        everything.IsChecked = false;
        Assert.True(saved.EverythingOff);

        Click(buttons[0]);                                   // add a folder
        Assert.Equal([@"C:\qzx\a", @"C:\qzx\b"], saved.ExcludedFolders);
        Assert.Equal(saved.ExcludedFolders, list.Items.Cast<string>());

        Click(buttons[1]);                                   // remove with nothing picked
        Assert.Equal(2, saved.ExcludedFolders.Count);
        list.SelectedIndex = 0;
        Click(buttons[1]);
        Assert.Equal([@"C:\qzx\b"], saved.ExcludedFolders);

        Click(buttons[2]);
        Assert.Equal(1, indexing);

        saved = new();                                       // changed elsewhere (a restore, reset)
        refresh();
        Assert.True(box.IsChecked);
        Assert.True(everything.IsChecked);
        Assert.Empty(list.Items);
    });

    private static IEnumerable<System.Windows.DependencyObject> Descendants(System.Windows.DependencyObject root) =>
        System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>().SelectMany(child => Descendants(child).Prepend(child));
}
