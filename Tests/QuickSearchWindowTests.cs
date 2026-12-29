using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;
using Dockhaven.Widgets;
using static Dockhaven.Tests.QuickSearchHarness;

namespace Dockhaven.Tests;

/// <summary>Typing never waits for a source, and a key pressed before the answer is in acts on that answer, not on the old one.</summary>
[Collection("UiText")]
public class QuickSearchWindowTests
{
    [Fact]
    public void EnterBeforeTheAnswerOpensTheAnswerToWhatIsTyped() => Run(window =>
    {
        using var gate = new ManualResetEventSlim(true);
        var opened = Fake(window, query => { Assert.True(gate.Wait(5000)); return [query + ".txt"]; });
        Box(window).Text = "one";
        Pump(() => Titles(window).SequenceEqual(["one.txt"]));

        gate.Reset();
        Box(window).Text = "two";
        Press(window, Key.Enter);            // the old row is still on screen
        Pump(() => true);
        Assert.Empty(opened);

        gate.Set();
        Pump(() => opened.Count > 0);
        Assert.Equal([@"C:\qzx-test\two.txt"], opened);
    });

    [Fact]
    public void MoreTypingDropsAHeldKey() => Run(window =>
    {
        using var gate = new ManualResetEventSlim();
        var opened = Fake(window, query => { Assert.True(gate.Wait(5000)); return [query + ".txt"]; });
        Box(window).Text = "one";
        Press(window, Key.Enter);
        Box(window).Text = "two";

        gate.Set();
        Pump(() => Titles(window).SequenceEqual(["two.txt"]));
        Assert.Empty(opened);
    });

    [Fact]
    public void ArrowsPressedBeforeTheAnswerMoveInIt() => Run(window =>
    {
        var opened = Fake(window, _ => ["a.txt", "b.txt", "c.txt"]);
        Box(window).Text = "x";
        Press(window, Key.Down);
        Press(window, Key.Down);
        Press(window, Key.Enter);

        Pump(() => opened.Count > 0);
        Assert.Equal([@"C:\qzx-test\c.txt"], opened);
    });

    [Fact]
    public void CtrlEnterOnAScriptOpensItsFolder() => Run(window =>
    {
        var opened = Fake(window, _ => ["run.bat"]);
        Box(window).Text = "run";
        Press(window, Key.LineFeed);

        Pump(() => opened.Count > 0);
        Assert.Equal([@"C:\qzx-test\"], opened);
    });

    [Fact]
    public void AWindowCommandRunsOnTheWindowThatWasInFront() => Run(window =>
    {
        var ran = new List<(WindowCommandId, nint)>();
        Set(window, "_windowCommand", new Action<WindowCommandId, nint>((id, target) => ran.Add((id, target))));
        typeof(QuickSearchWindow).GetProperty("WindowBefore", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(window, (nint)42);
        Set(window, "_engine", new QuickSearchEngine(new WindowCommandSource()));
        Box(window).Text = "right half";
        Press(window, Key.Enter);

        Pump(() => ran.Count > 0);
        Assert.Equal([(WindowCommandId.RightHalf, (nint)42)], ran);
    });

    [Fact]
    public void RowsOutOfSightAreNotBuilt() => Run(window =>
    {
        Fake(window, _ => [.. Enumerable.Range(0, 7).Select(i => i + ".txt")]);
        var list = Field<ItemsControl>(window, "_list");
        list.MaxHeight = 120;                 // room for two or three rows
        Box(window).Text = "x";
        Pump(() => Titles(window).Count == 7);
        LayOut(window);

        var built = Descendants(list).OfType<Border>().Count(b => System.Windows.Automation.AutomationProperties.GetName(b).Length > 0);
        Assert.InRange(built, 1, 5);
    });

    [Fact]
    public void ANewAnswerStartsAtItsTop() => Run(window =>
    {
        Fake(window, query => [.. Enumerable.Range(0, 7).Select(i => query + i + ".txt")]);
        var list = Field<ItemsControl>(window, "_list");
        list.MaxHeight = 120;
        Box(window).Text = "x";
        Pump(() => Titles(window).FirstOrDefault() == "x0.txt");
        LayOut(window);
        var scroll = Descendants(list).OfType<ScrollViewer>().Single();
        Press(window, Key.Up);                // the last row
        list.UpdateLayout();
        Assert.True(scroll.VerticalOffset > 0);

        Box(window).Text = "y";
        Pump(() => Titles(window).FirstOrDefault() == "y0.txt");
        list.UpdateLayout();
        Assert.Equal(0, scroll.VerticalOffset);
    });

    [Fact]
    public void EnterWaitsForTheSlowSourceUnlessARowWasPicked() => Run(window =>
    {
        using var gate = new ManualResetEventSlim();
        var opened = Fake(window, _ => []);
        Set(window, "_engine", new QuickSearchEngine(
            new Source(_ => { Assert.True(gate.Wait(5000)); return ["slow.txt"]; }),
            new Source(_ => ["fast.txt"])));
        Box(window).Text = "a";
        Press(window, Key.Enter);
        Pump(() => Titles(window).SequenceEqual(["fast.txt"]));
        Assert.Empty(opened);                 // the slow source may hold the row that belongs on top

        gate.Set();
        Pump(() => opened.Count > 0);
        Assert.Equal([@"C:\qzx-test\slow.txt"], opened);

        opened.Clear();
        gate.Reset();
        Box(window).Text = "b";
        Pump(() => !Field<bool>(window, "_complete") && Field<string>(window, "_shownFor") == "b");
        Press(window, Key.Down);              // the user picks the row that is there
        Press(window, Key.Enter);
        Assert.Equal([@"C:\qzx-test\fast.txt"], opened);
        gate.Set();
    });

    [Fact]
    public void APickedRowThatIsNotThereDoesNotLetEnterGoEarly() => Run(window =>
    {
        using var gate = new ManualResetEventSlim();
        var opened = Fake(window, _ => []);
        Set(window, "_engine", new QuickSearchEngine(
            new Source(_ => { Assert.True(gate.Wait(5000)); return ["picked.txt"]; }),
            new Source(_ => ["other.txt"])));
        Box(window).Text = "a";
        Pump(() => Titles(window).SequenceEqual(["other.txt"]));
        Set(window, "_chosenResult", @"file:C:\qzx-test\picked.txt");   // picked before this answer, as by a pointer over an old row
        Press(window, Key.Enter);
        Assert.Empty(opened);

        gate.Set();
        Pump(() => opened.Count > 0);
        Assert.Equal([@"C:\qzx-test\picked.txt"], opened);
    });

    [Fact]
    public void APointerThatRestsPicksNothing() => Run(window =>
    {
        using var gate = new ManualResetEventSlim();
        var opened = Fake(window, _ => []);
        Set(window, "_engine", new QuickSearchEngine(
            new Source(_ => { Assert.True(gate.Wait(5000)); return ["slow.txt"]; }),
            new Source(_ => ["a.txt", "b.txt"])));
        Box(window).Text = "a";
        Press(window, Key.Enter);
        Pump(() => Titles(window).SequenceEqual(["a.txt", "b.txt"]));
        PointerOver(window, 1, new Point(500, 400));    // the list appeared under it
        PointerOver(window, 1, new Point(500, 400));

        gate.Set();
        Pump(() => opened.Count > 0);
        Assert.Equal([@"C:\qzx-test\slow.txt"], opened);

        PointerOver(window, 2, new Point(500, 401));    // now it moves
        Press(window, Key.Enter);
        Assert.Equal(@"C:\qzx-test\b.txt", opened[^1]);
    });

    [Fact]
    public void AKeyPressedWhileNoRowIsInYetWaits() => Run(window =>
    {
        using var gate = new ManualResetEventSlim();
        var opened = Fake(window, _ => { Assert.True(gate.Wait(5000)); return ["a.txt", "b.txt"]; });
        Box(window).Text = "a";
        Pump(() => !Field<bool>(window, "_complete") && Field<string>(window, "_shownFor") == "a");
        Assert.Empty(Titles(window));
        Press(window, Key.Down);
        Press(window, Key.Enter);

        gate.Set();
        Pump(() => opened.Count > 0);
        Assert.Equal([@"C:\qzx-test\b.txt"], opened);
    });

    [Fact]
    public void AnAnswerThatIsStillComingReplacesTheWaitingRow() => Run(window =>
    {
        var reply = new TaskCompletionSource<string>();
        var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dh-rates-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var opened = Fake(window, _ => []);
            var rates = new DailyRates(() => reply.Task, () => new DateTime(2026, 12, 25, 8, 0, 0, DateTimeKind.Utc), file);
            Set(window, "_engine", new QuickSearchEngine(new CalculatorSource(TimeProvider.System, metric: true, fahrenheit: false, null, "IQD", rates)));
            Box(window).Text = "100 usd to iqd";
            Pump(() => Titles(window).SequenceEqual([UiText.Get("CalcRatesFetching")]));
            Press(window, Key.Enter);                       // nothing to copy yet
            Assert.Empty(opened);

            reply.SetResult(DailyRatesTests.Reply);
            Pump(() => Titles(window).Count == 1 && Titles(window)[0].EndsWith(" IQD", StringComparison.Ordinal));
        }
        finally { System.IO.File.Delete(file); }
    });

    [Fact]
    public void AnArrowSearchShowsOnlyMenuCommandsAndRunsOneOnEnter() => Run(window =>
    {
        using var target = new MenuTarget();
        Fake(window, _ => ["not.txt"]);
        var run = new List<string>();
        Set(window, "<WindowBefore>k__BackingField", target.Handle);
        Set(window, "_runMenu", (Action<MenuResult>)(result => run.Add(result.Title)));

        Box(window).Text = ">save";
        Pump(() => Titles(window).SequenceEqual(["Save"]));
        Assert.Empty(run);                    // showing a command runs nothing
        Press(window, Key.Enter);
        Assert.Equal(["Save"], run);

        Box(window).Text = "save";            // without the ">" the other sources answer again
        Pump(() => Titles(window).SequenceEqual(["not.txt"]));
    });

    [Fact]
    public void WhileTheMenusAreReadTheListSaysSo() => Run(window =>
    {
        using var gate = new ManualResetEventSlim();
        Fake(window, _ => []);
        Set(window, "_menus", new QuickSearchEngine(new Source(_ => { Assert.True(gate.Wait(5000)); return ["read.txt"]; })));

        Box(window).Text = ">a";
        Pump(() => Titles(window).SequenceEqual([UiText.Get("MenuSearchReading")]));

        gate.Set();
        Pump(() => Titles(window).SequenceEqual(["read.txt"]));
    });

    [Fact]
    public void APickedRowStaysWhenAnotherSourceAnswersWithMore() => Run(window =>
    {
        using var gate = new ManualResetEventSlim();
        var opened = Fake(window, _ => []);
        Set(window, "_engine", new QuickSearchEngine(
            new Source(_ => { Assert.True(gate.Wait(5000)); return [.. Enumerable.Range(0, 8).Select(i => i + ".txt")]; }),
            new Source(_ => ["picked.txt"])));
        Box(window).Text = "a";
        Pump(() => Titles(window).SequenceEqual(["picked.txt"]));
        Press(window, Key.Down);              // picks the one row there is

        gate.Set();
        Pump(() => Field<bool>(window, "_complete"));
        Assert.Equal(["0.txt", "1.txt", "2.txt", "3.txt", "4.txt", "5.txt", "picked.txt"], Titles(window));
        Press(window, Key.Enter);
        Assert.Equal([@"C:\qzx-test\picked.txt"], opened);
    });

    /// <summary>Files go under apps, sums and commands: while one of those is on top, no file answer can change what Enter does.</summary>
    [Fact]
    public void EnterDoesNotWaitForFilesWhenTheTopRowCannotChange() => Run(window =>
    {
        using var gate = new ManualResetEventSlim();
        var opened = Fake(window, _ => []);
        var ran = new List<WindowCommandId>();
        Set(window, "_windowCommand", new Action<WindowCommandId, nint>((id, _) => ran.Add(id)));
        Set(window, "_engine", new QuickSearchEngine(new WindowCommandSource(), new SlowFiles(gate), new WebSource([])));

        Box(window).Text = "right half";
        Press(window, Key.Enter);             // before any row is in
        Pump(() => ran.Count == 1);

        Box(window).Text = "left half";
        Pump(() => Field<string>(window, "_shownFor") == "left half");
        Press(window, Key.Enter);             // and on the rows that are there
        Assert.Equal([WindowCommandId.RightHalf, WindowCommandId.LeftHalf], ran);

        Box(window).Text = "qzx nothing";     // only the web search: a file would go above it
        Press(window, Key.Enter);
        Pump(() => Field<string>(window, "_shownFor") == "qzx nothing");
        Assert.Empty(opened);
        gate.Set();
        Pump(() => opened.Count == 1);
    });

    [Fact]
    public void EnterStillWaitsForASlowSourceThatIsNotOfFiles() => Run(window =>
    {
        using var gate = new ManualResetEventSlim();
        Fake(window, _ => []);
        var ran = new List<WindowCommandId>();
        Set(window, "_windowCommand", new Action<WindowCommandId, nint>((id, _) => ran.Add(id)));
        Set(window, "_engine", new QuickSearchEngine(new WindowCommandSource(), new Source(_ => { Assert.True(gate.Wait(5000)); return []; })));

        Box(window).Text = "right half";
        Press(window, Key.Enter);
        Pump(() => Field<string>(window, "_shownFor") == "right half");
        Assert.Empty(ran);
        gate.Set();
        Pump(() => ran.Count == 1);
    });

    /// <summary>A folder on a mapped drive: nothing is asked of the drive before the preview, which asks the person first.</summary>
    [Fact]
    public void AResultOnAMappedDriveOpensThePreviewWithoutAskingTheDrive() => QuickSearchHarness.Run(window =>
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-mapped-");
        try
        {
            var opened = Fake(window, _ => []);
            Set(window, "_engine", new QuickSearchEngine(new OneFile(folder.FullName)));
            Set(window, "_drive", (Func<string, DriveType>)(_ => DriveType.Network));
            Field<TextBox>(window, "_box").Text = "qzx";
            Pump(() => Titles(window).Contains("qzx folder"));

            Press(window, Key.Enter);

            Assert.Equal([folder.FullName], opened);      // the preview, not the folder itself
        }
        finally { folder.Delete(true); }
    });

    [Fact]
    public void ThePreviewOfAMappedDriveAsksTheDriveOnlyWhenOpenIsPressed()
    {
        Sta.Run(() => TestApplication.Ensure());
        var folder = Directory.CreateTempSubdirectory("dockhaven-mapped-");
        try
        {
            var launched = new List<string>();
            var actions = QuickSearchWindow.FileActions(folder.FullName, launched.Add, _ => DriveType.Network);

            // Whether it is a folder is not known yet, so "Open" is offered; pressed, it opens the folder as a folder.
            Assert.Equal([UiText.Get("OpenItem"), UiText.Get("AppGridShowLocation")], actions.Select(action => action.Name));
            actions[0].Run();
            Assert.Equal([folder.FullName + Path.DirectorySeparatorChar], launched);
        }
        finally { folder.Delete(true); }
    }

    /// <summary>A folder kept in the cloud is on this PC's own drive: asking whether it is there downloads nothing.</summary>
    [Fact]
    public void ACloudFolderIsStillKnownAsAFolder()
    {
        Sta.Run(() => TestApplication.Ensure());
        var folder = Directory.CreateTempSubdirectory("dockhaven-cloud-");
        try
        {
            folder.Attributes |= FileAttributes.Offline;
            folder.Refresh();
            Assert.True(folder.Attributes.HasFlag(FileAttributes.Offline));

            var actions = QuickSearchWindow.FileActions(folder.FullName, _ => { });

            Assert.Equal([UiText.Get("AppGridShowLocation")], actions.Select(action => action.Name));
        }
        finally { folder.Delete(true); }
    }

    private sealed class OneFile(string path) : IQuickSource
    {
        public IReadOnlyList<QuickResult> Find(string query, CancellationToken cancel) =>
            [new FileResult(new SearchWidget.Entry("qzx folder", path, false))];
    }

    private sealed class SlowFiles(ManualResetEventSlim gate) : IQuickSource
    {
        public bool Files => true;
        public IReadOnlyList<QuickResult> Find(string query, CancellationToken cancel)
        {
            gate.Wait(10000, CancellationToken.None);
            return [];
        }
    }


    /// <summary>A row shows the picture of the file's kind at once; its own icon is read off the window thread.</summary>
    [Fact]
    public void AFileRowDoesNotWaitForTheDiskToDrawItsIcon() => Run(window =>
    {
        using var disk = new ManualResetEventSlim();
        var own = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
        own.Freeze();
        var readers = new System.Collections.Concurrent.ConcurrentQueue<int>();
        Set(window, "_filePicture", (Func<string, ImageSource?>)(_ =>
        {
            readers.Enqueue(Environment.CurrentManagedThreadId);
            disk.Wait(TimeSpan.FromSeconds(2));
            return own;
        }));
        var draw = typeof(QuickSearchWindow).GetMethod("FilePicture", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        FrameworkElement Draw(string path) => (FrameworkElement)draw.Invoke(window, [path, false])!;
        var folder = System.IO.Path.GetTempPath();

        var first = Draw(System.IO.Path.Combine(folder, "one.txt"));
        var second = Draw(System.IO.Path.Combine(folder, "two.pdf"));

        Assert.NotNull(Image(first).Source); // the kind's
        Assert.NotSame(own, Image(first).Source);
        disk.Set();
        QuickSearchHarness.Pump(() => Image(first).Source == own && Image(second).Source == own);
        Assert.DoesNotContain(Environment.CurrentManagedThreadId, readers);
        // Read once: a row that is built again has it at once.
        Assert.Same(own, Image(Draw(System.IO.Path.Combine(folder, "one.txt"))).Source);
        Assert.Equal(2, readers.Count);

        static Image Image(FrameworkElement drawn) => drawn as Image ?? (Image)((Decorator)drawn).Child;
    });
    /// <summary>Second check: closing drops the icon reads still waiting, and one thread reads for every window.</summary>
    [Fact]
    public void ClosingDropsTheIconReadsThatWaitAndEveryWindowSharesOneReader()
    {
        using var disk = new ManualResetEventSlim();
        var reads = new System.Collections.Concurrent.ConcurrentQueue<(string File, int Thread)>();
        var reader = (Func<string, ImageSource?>)(path =>
        {
            reads.Enqueue((System.IO.Path.GetFileName(path), Environment.CurrentManagedThreadId));
            disk.Wait(TimeSpan.FromSeconds(5));
            return null;
        });
        static void Draw(QuickSearchWindow window, string name) =>
            typeof(QuickSearchWindow).GetMethod("FilePicture", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(window, [System.IO.Path.Combine(System.IO.Path.GetTempPath(), name), false]);

        Run(window =>
        {
            Set(window, "_filePicture", reader);
            Draw(window, "held.txt");
            Draw(window, "waiting.txt");
            QuickSearchHarness.Pump(() => !reads.IsEmpty);
            typeof(QuickSearchWindow).GetMethod("OnClosed", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(window, [EventArgs.Empty]);
        });
        disk.Set();
        Run(window =>
        {
            Set(window, "_filePicture", reader);
            Draw(window, "next.txt");
            QuickSearchHarness.Pump(() => reads.Any(read => read.File == "next.txt"));
        });

        Assert.Equal(["held.txt", "next.txt"], reads.Select(read => read.File));
        Assert.Single(reads.Select(read => read.Thread).Distinct());
    }

    private static void PointerOver(QuickSearchWindow window, int row, Point at) =>
        typeof(QuickSearchWindow).GetMethod("PointerOver", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(window, [Field<ItemsControl>(window, "_list").Items[row], at]);

    /// <summary>Replaces the window's sources by one that gives these file names, and records what a row opens.</summary>
    private static List<string> Fake(QuickSearchWindow window, Func<string, string[]> names)
    {
        var opened = new List<string>();
        // Opening a row dismisses the window with a fade whose easing belongs to another test's thread: count it as closing already.
        typeof(OverlayWindow).GetField("_dismissing", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window, true);
        Set(window, "_engine", new QuickSearchEngine(new Source(names)));
        Set(window, "_launch", (Func<string, bool>)(target => { opened.Add(target); return true; }));
        Set(window, "_preview", (Action<string>)opened.Add);      // a file row opens its preview
        return opened;
    }

    private static List<string> Titles(QuickSearchWindow window) =>
        [.. Field<ItemsControl>(window, "_list").Items.Cast<object>().Select(row => (string)row.GetType().GetProperty("Title")!.GetValue(row)!)];

    private static void Press(QuickSearchWindow window, Key key) =>
        typeof(QuickSearchWindow).GetMethod("Press", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, [key]);

    /// <summary>Lays the window's content out in a window handle that is never shown: scrolling needs a presentation source.</summary>
    private static void LayOut(QuickSearchWindow window)
    {
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        _ = new HwndSource(new HwndSourceParameters("quick-search-test") { WindowStyle = 0, Width = 1920, Height = 1080 }) { RootVisual = content };
        content.Measure(new Size(1920, 1080));
        content.Arrange(new Rect(0, 0, 1920, 1080));
        content.UpdateLayout();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var deeper in Descendants(child)) yield return deeper;
        }
    }

    private sealed class Source(Func<string, string[]> names) : IQuickSource
    {
        public IReadOnlyList<QuickResult>? Find(string query, CancellationToken cancel) =>
            [.. names(query).Select(name => new FileResult(new SearchWidget.Entry(name, @"C:\qzx-test\" + name, false)))];
    }
}
