using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Reading and running the menu of another window. Only windows the tests make themselves are ever touched.</summary>
[Collection(Timed.Name)]   // messages with a time limit of their own, and UiText
public class MenuSearchTests
{
    private static string Describe(WindowMenuCommand command) =>
        string.Join(">", command.Path.Select(step => step.Label)) + (command.Shortcut.Length == 0 ? "" : " [" + command.Shortcut + "]");

    private static WindowMenuCommand Command(nint window, string label) => ApplicationWindowMenu.Read(window).Single(c => c.Label == label);

    [Fact]
    public void ReadsEveryCommandThatCanRun() => Sta.Run(() =>
    {
        using var target = new MenuTarget();

        var read = ApplicationWindowMenu.Read(target.Handle).Select(Describe).ToList();

        Assert.Equal(["File>Open... [Ctrl+O]", "File>Save [Ctrl+S]", "File>Recent>report.txt", "Edit>Cut & keep"], read.Take(4));
        Assert.Equal(11, read.Count);    // the grayed Print is not there, all eight of Edit are
        Assert.Equal(["init", "open File", "open Recent", "close Recent", "close File", "open Edit", "close Edit"], target.Heard());
    });

    [Fact]
    public void RunsACommandInsideAMenuLoop() => Sta.Run(() =>
    {
        using var target = new MenuTarget();
        var command = Command(target.Handle, "report.txt");
        target.Heard();
        target.Log.Clear();

        Assert.True(ApplicationWindowMenu.Invoke(command));

        Assert.Equal(["enter loop", "init", "open File", "open Recent", "command 201", "close Recent", "close File", "exit loop"], target.Heard());
    });

    [Fact]
    public void AMenuThatCountsByPositionIsToldThePosition() => Sta.Run(() =>
    {
        using var target = new MenuTarget();
        var command = Command(target.Handle, "Save");
        target.NotifyByPosition();

        Assert.True(ApplicationWindowMenu.Invoke(command));

        Assert.Contains("menu command File 1", target.Heard());
        Assert.DoesNotContain("command 102", target.Heard());
    });

    [Fact]
    public void AnEntryThatIsNoLongerTheSameNeverRuns() => Sta.Run(() =>
    {
        using var target = new MenuTarget();
        var command = Command(target.Handle, "Save");
        target.Rename(target.File, 1, 102, "Delete everything");

        Assert.False(ApplicationWindowMenu.Invoke(command));

        Assert.DoesNotContain(target.Heard(), line => line.StartsWith("command"));
        Assert.Equal("exit loop", target.Heard()[^1]);
    });

    [Fact]
    public void TheSameEntryRunsWithTheIdItHasNow() => Sta.Run(() =>
    {
        using var target = new MenuTarget();
        var command = Command(target.Handle, "Save");
        target.Rename(target.File, 1, 909, "&Save\tCtrl+S");

        Assert.True(ApplicationWindowMenu.Invoke(command));

        Assert.Contains("command 909", target.Heard());
        Assert.DoesNotContain("command 102", target.Heard());
    });

    [Fact]
    public void AHungWindowHoldsNothingUp() => Sta.Run(() =>
    {
        using var target = new MenuTarget();
        var command = Command(target.Handle, "Save");
        target.Freeze();
        var clock = Stopwatch.StartNew();

        ApplicationWindowMenu.Read(target.Handle);
        Assert.False(ApplicationWindowMenu.Invoke(command));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), clock.Elapsed.ToString());
    });

    private static MenuResult Picked(nint window, Func<bool> run) => new(window, new AppCommand("Save", "File", "", run), 0);

    [Fact]
    public void RunningACommandNeverWaitsForTheProgram() => Sta.Run(() =>
    {
        using var target = new MenuTarget();
        using var answers = new ManualResetEventSlim();
        using var done = new ManualResetEventSlim();
        target.Freeze();
        var clock = Stopwatch.StartNew();

        // Bringing a window to the front waits for its program, as this stand-in does.
        MenuSearch.Run(Picked(target.Handle, () => { done.Set(); return true; }), _ => answers.Wait(3000) || true, _ => { });
        var took = clock.Elapsed;
        answers.Set();

        Assert.True(took < TimeSpan.FromSeconds(1), took.ToString());
        Assert.True(done.Wait(5000));
    });

    [Fact]
    public void AProgramThatStoppedAnsweringIsNotBroughtForwardAndTheUserIsTold() => Sta.Run(() =>
    {
        using var target = new MenuTarget();
        target.Freeze();
        Assert.True(SpinWait.SpinUntil(() => IsHungAppWindow(target.Handle), 15000), "Windows did not call the window hung.");
        var touched = false;
        var said = new List<(string Key, int Thread)>();
        var frame = new DispatcherFrame();

        MenuSearch.Run(Picked(target.Handle, () => touched = true), _ => touched = true,
            key => { said.Add((key, Environment.CurrentManagedThreadId)); frame.Continue = false; });
        var timeout = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Normal, (_, _) => frame.Continue = false,
            Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timeout.Stop();

        Assert.Equal([("MenuSearchNotResponding", Environment.CurrentManagedThreadId)], said);
        Assert.False(touched);
        Dispatcher.CurrentDispatcher.InvokeShutdown();
    });

    [Fact]
    public void TheCommandTargetOfAHiddenOwnersScreenIsTheScreen() => Sta.Run(() =>
    {
        using var target = new MenuTarget(visible: true);
        var owner = target.OwnByAHiddenWindow();
        Assert.Equal(owner, GetAncestor(target.Handle, 3 /* GA_ROOTOWNER */));

        var found = NativeWindowTracker.CommandTarget(target.Handle, 0, _ => false);

        Assert.NotEqual(owner, found);
        Assert.Equal(target.Handle, found);
        Assert.Equal(["Save | File \u00B7 Ctrl+S"], Find(new MenuSource(found), ">sav"));
    });

    [Fact]
    public void WithTheKeyboardOnTheDockTheCommandTargetIsTheWindowBeforeIt() => Sta.Run(() =>
    {
        using var program = new MenuTarget();
        using var dock = new TestTarget();

        // The window in front is ours: what the keys were taken from is meant, and never another window of ours.
        Assert.Equal(program.Handle, NativeWindowTracker.CommandTarget(dock.Handle, program.Handle, window => window == dock.Handle));
        Assert.Equal(0, NativeWindowTracker.CommandTarget(dock.Handle, dock.Handle, window => window == dock.Handle));
        Assert.Equal(0, NativeWindowTracker.CommandTarget(dock.Handle, 0, window => window == dock.Handle));
        // With another program in front, that one.
        Assert.Equal(program.Handle, NativeWindowTracker.CommandTarget(program.Handle, dock.Handle, window => window == dock.Handle));
    });

    [Fact]
    public void AClickMadeWithTheDockKeyboardStillKnowsTheWindow() => Sta.Run(() =>
    {
        var button = new System.Windows.Controls.Button();
        nint during = -1;
        button.Click += (_, _) => during = MainWindow.ClickedFromKeys;

        MainWindow.ClickFromKeys(button, 42);

        Assert.Equal(42, during);
        Assert.Equal(0, MainWindow.ClickedFromKeys);
    });

    [Fact]
    public void TheDockNamesTheWindowItsKeyboardWasTakenFrom()
    {
        // A dock that was never started: only the two fields the answer is made of are set.
        var dock = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        void Set(string field, object value) => typeof(MainWindow).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(dock, value);
        Set("_foregroundBeforeKeys", (nint)42);
        Assert.Equal(0, dock.WindowBehindKeys);

        Set("_keyboardOnDock", true);

        Assert.Equal(42, dock.WindowBehindKeys);
    }

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsHungAppWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);

    private static List<string> Find(MenuSource source, string query) =>
    [
        .. source.Find(query, default).Select(row => row switch
        {
            MenuResult result => result.Title + " | " + result.Detail,
            MenuNote note => "note " + note.Key,
            _ => row.Id
        })
    ];

    [Fact]
    public void AQueryFindsByNameOrByTheWayToIt() => Sta.Run(() =>
    {
        using var target = new MenuTarget();
        var source = new MenuSource(target.Handle);

        Assert.Equal(["Save | File \u00B7 Ctrl+S"], Find(source, ">sav"));
        Assert.Equal(["Save | File \u00B7 Ctrl+S"], Find(source, "> file save"));
        Assert.Equal(["report.txt | File \u203A Recent"], Find(source, ">report"));
        Assert.Equal(11, Find(source, ">").Count);
        Assert.Equal(["note MenuSearchNoMatch"], Find(source, ">qzx"));
        // Read once for this window: every further key searches what is already known.
        Assert.Single(target.Heard(), line => line == "init");
    });

    [Theory]
    [InlineData("Open...", "Open...\u200E")]
    [InlineData("Save", "Save")]
    [InlineData("\u0641\u062A\u062D...", "\u0641\u062A\u062D...")]
    public void TheDotsOfAnEnglishNameStayAtItsEnd(string label, string shown) =>
        Assert.Equal(shown, new MenuResult(0, new AppCommand(label, "", "", () => true), 0).Title);

    [Fact]
    public void AStoppedReadIsNotKept() => Sta.Run(() =>
    {
        using var target = new MenuTarget();
        var source = new MenuSource(target.Handle);

        Assert.Empty(source.Find(">save", new CancellationToken(canceled: true)));

        Assert.Equal(["Save | File \u00B7 Ctrl+S"], Find(source, ">save"));
    });

    [Fact]
    public void NoWindowAndNoMenusSaySo() => Sta.Run(() =>
    {
        using var bare = new TestTarget();

        Assert.Equal(["note MenuSearchNone"], Find(new MenuSource(0), ">save"));
        Assert.Equal(["note MenuSearchNone"], Find(new MenuSource(bare.Handle), ">save"));
    });

    [Fact]
    public void AnElevatedProgramIsNotTouched() => Sta.Run(() =>
    {
        using var target = new MenuTarget();

        Assert.Equal(["note MenuSearchElevated"], Find(new MenuSource(target.Handle, elevated: _ => true), ">save"));
        Assert.Empty(target.Heard());
    });

    [Fact]
    public void AHungProgramNeverStallsTheSearch() => Sta.Run(() =>
    {
        using var target = new ButtonTarget();
        target.Freeze();
        var clock = Stopwatch.StartNew();

        new MenuSource(target.Handle).Find(">alpha", default);

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(4), clock.Elapsed.ToString());
    });

    [Fact]
    public void AWindowWithoutAMenuShowsItsButtons() => Sta.Run(() =>
    {
        using var target = new ButtonTarget();
        var source = new MenuSource(target.Handle);

        // Not the grayed button, and not Minimize or Close of the title bar.
        Assert.Equal(["Alpha command | "], Find(source, ">"));

        var found = (MenuResult)source.Find(">alpha", default).Single();
        Assert.True(found.Command.Run());
        SpinWait.SpinUntil(() => target.Log.Contains("clicked 1"), 3000);
        Assert.Contains("clicked 1", target.Log);
    });

    [Fact]
    public void AButtonThatChangedItsTextIsNotPressed() => Sta.Run(() =>
    {
        using var target = new ButtonTarget();
        var found = (MenuResult)new MenuSource(target.Handle).Find(">alpha", default).Single();
        target.Rename("Format the disk");

        Assert.False(found.Command.Run());

        Assert.DoesNotContain("clicked 1", target.Heard());
    });
}
