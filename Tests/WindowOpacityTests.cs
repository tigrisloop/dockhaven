using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The per-app look and place rules (item 29). No test here touches a window that is not its own.</summary>
public sealed class AppWindowRuleTests
{
    private const string App = @"c:\apps\a.exe";

    private static AppWindowRule Parsed(string rule) =>
        Preferences.Parse($$"""{ "WindowRules": { "c:\\apps\\a.exe": {{rule}} } }""")!.WindowRules[App];

    [Fact]
    public void ANewFieldAloneKeepsTheRule()
    {
        Assert.Equal(60, Parsed("""{ "Opacity": 60 }""").Opacity);
        Assert.True(Parsed("""{ "OnTop": true }""").OnTop);
        Assert.Equal(new AppWindowPosition(0.5, 0, 0.5, 1),
            Parsed("""{ "Position": { "X": 0.5, "Y": 0, "Width": 0.5, "Height": 1 } }""").Position);
    }

    [Fact]
    public void ARuleOfAnOldFileLoadsAsBefore()
    {
        var rule = Parsed("""{ "Display": "B", "Maximize": true }""");
        Assert.Equal(new AppWindowRule("B", true), rule);
        Assert.Equal((0, false, null), (rule.Opacity, rule.OnTop, rule.Position));
    }

    [Theory]
    [InlineData(1, 30)]
    [InlineData(30, 30)]
    [InlineData(99, 99)]
    [InlineData(100, 0)] // opaque is no rule
    [InlineData(250, 0)]
    [InlineData(-5, 0)]
    public void AWindowIsNeverLessThanThirtyPercentVisible(int saved, int used)
    {
        var rule = Parsed($$"""{ "Opacity": {{saved}}, "HideFromDock": true }""");
        Assert.Equal(used, rule.Opacity);
    }

    [Fact]
    public void APositionFromAFileStaysInsideTheWorkArea()
    {
        Assert.Equal(new AppWindowPosition(0.75, 0, 0.25, 1),
            Parsed("""{ "Position": { "X": 7, "Y": -3, "Width": 0.25, "Height": 9 } }""").Position);
        Assert.Null(Parsed("""{ "Position": { "X": 0, "Y": 0, "Width": 0, "Height": 1 }, "OnTop": true }""").Position);
        var empty = Preferences.Parse("""{ "WindowRules": { "a.exe": { "Opacity": 100 }, "b.exe": { "Position": {} } } }""")!;
        Assert.Empty(empty.WindowRules);
    }

    [Fact]
    public void ADisplayThatIsNullInAFileIsNoDisplay() =>
        Assert.Equal("", Parsed("""{ "Display": null, "Position": { "X": 0, "Y": 0, "Width": 1, "Height": 1 } }""").Display);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInstalledWebAppsRuleGoesBeforeItsBrowsers(bool browserFirst)
    {
        const string browser = @"c:\apps\msedge.exe", id = "web.example-1234_abc!App";
        var app = InstalledApp.ShellPrefix + id;
        var rules = new Dictionary<string, AppWindowRule>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in browserFirst ? new[] { browser, app } : [app, browser]) rules[key] = new() { OnTop = true };
        var window = new TrackedWindow(1, "Web", browser, AppId: id);

        Assert.Equal(app, AppRules.FindKey(rules, window));
        Assert.Equal(browser, AppRules.FindKey(rules, window with { AppId = "Microsoft.Edge" }));
        rules.Remove(app);
        Assert.Equal(browser, AppRules.FindKey(rules, window));
    }

    [Fact]
    public void APositionIsKeptAsPartsOfTheWorkArea()
    {
        var work = new System.Windows.Int32Rect(1920, 40, 2000, 1000);
        var saved = AppWindowPosition.From(new(2420, 290, 1000, 500), work);
        Assert.Equal(new AppWindowPosition(0.25, 0.25, 0.5, 0.5), saved);
        // Another size of screen: the same parts of it.
        Assert.Equal(new System.Windows.Int32Rect(250, 200, 500, 400), saved.On(new(0, 0, 1000, 800)));
    }
}

/// <summary>Windows as <see cref="WindowOpacity"/> sees them.</summary>
internal sealed class FakeLooks : IWindowLooks
{
    internal sealed class Window
    {
        internal long Started = 1;
        internal WindowTraits Traits;
        internal bool Layered, OwnDrawing, Topmost, Refuses;
        internal byte Alpha = 255;
        /// <summary>Windows takes the request for on top; the program does not do it.</summary>
        internal bool KeepsOrder;
        /// <summary>The request waits in the program's queue until <see cref="Arrive"/>.</summary>
        internal bool Busy;
        /// <summary>The program does not take a change of its style until <see cref="TakeStyle"/>.</summary>
        internal bool Stalls;
        internal readonly List<Action> Styles = [];
        internal void TakeStyle()
        {
            Stalls = false;
            var waiting = Styles.ToArray();
            Styles.Clear();
            foreach (var take in waiting) take();
        }
        internal readonly List<bool> Queued = [];
        internal void Arrive()
        {
            foreach (var on in Queued) Topmost = on;
            Queued.Clear();
            Busy = false;
        }
    }

    internal readonly Dictionary<nint, Window> All = new() { [1] = new(), [2] = new() };
    internal Window this[nint window] => All[window];
    /// <summary>Runs before every change.</summary>
    internal Action? Changing;
    internal int Changes;

    public WindowId? Identify(nint window) => All.TryGetValue(window, out var w) ? new(window, w.Started) : null;
    public WindowTraits Traits(nint window) => All[window].Traits;
    public bool Layered(nint window) => All[window].Layered;
    public bool OwnDrawing(nint window) => All[window].OwnDrawing;
    public bool Topmost(nint window) => All[window].Topmost;
    public Task<bool> SetAlpha(nint window, byte alpha) => Style(window, w => (w.Layered, w.Alpha) = (true, alpha));
    public Task<bool> Opaque(nint window) => Style(window, w => (w.Layered, w.Alpha) = (false, 255));

    private Task<bool> Style(nint window, Action<Window> change)
    {
        if (!All[window].Stalls) return Task.FromResult(Change(window, change));
        var done = new TaskCompletionSource<bool>();
        All[window].Styles.Add(() => done.SetResult(Change(window, change)));
        return done.Task;
    }
    public bool SetTopmost(nint window, bool on) => Change(window, w =>
    {
        if (w.KeepsOrder) return;
        if (w.Busy) w.Queued.Add(on);
        else w.Topmost = on;
    });

    private bool Change(nint window, Action<Window> change)
    {
        Changing?.Invoke();
        if (All[window].Refuses) return false;
        Changes++;
        change(All[window]);
        return true;
    }
}

/// <summary>The one short look, run when the test says so.</summary>
internal sealed class FakeLater
{
    internal readonly List<Action> Due = [];
    internal IDisposable After(TimeSpan time, Action then)
    {
        Due.Add(then);
        return new Stop(() => Due.Remove(then));
    }

    internal void Run()
    {
        var due = Due.ToArray();
        Due.Clear();
        foreach (var then in due) then();
    }

    private sealed class Stop(Action stop) : IDisposable { public void Dispose() => stop(); }
}

public sealed class WindowOpacityTests : IDisposable
{
    private const string App = @"c:\apps\a.exe", Other = @"c:\apps\b.exe";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dh-looks-" + Guid.NewGuid().ToString("N"));
    private readonly FakeLooks _windows = new();
    private string Journal => Path.Combine(_folder, WindowOpacity.JournalName);
    private static readonly TrackedWindow[] Open = [new(1, "A", App), new(2, "B", Other)];

    public WindowOpacityTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, true);

    private readonly FakeLater _later = new();
    private WindowOpacity Looks() => new(_windows, Journal, _later.After, action => action());
    private static Dictionary<string, AppWindowRule> Rules(AppWindowRule rule) => new(StringComparer.OrdinalIgnoreCase) { [App] = rule };
    private static readonly Dictionary<string, AppWindowRule> None = [];

    [Fact]
    public void ARuleLooksAfterTheWindowsOfItsAppAndNoOther()
    {
        Looks().Sync(Rules(new() { Opacity = 30, OnTop = true }), Open);
        Assert.Equal((true, (byte)77, true), (_windows[1].Layered, _windows[1].Alpha, _windows[1].Topmost)); // 77 of 255 is 30 percent
        Assert.Equal((false, false), (_windows[2].Layered, _windows[2].Topmost));
    }

    [Fact]
    public void WhatAWindowWasIsWrittenDownBeforeTheFirstChange()
    {
        var written = new List<bool>();
        _windows.Changing = () => written.Add(File.Exists(Journal));
        Looks().Sync(Rules(new() { Opacity = 50, OnTop = true }), Open);
        Assert.Equal([true, true], written);
    }

    [Fact]
    public void NoJournalNoChange()
    {
        Directory.CreateDirectory(Journal); // it cannot be written
        Looks().Sync(Rules(new() { Opacity = 50, OnTop = true }), Open);
        Assert.Equal(0, _windows.Changes);
    }

    [Fact]
    public void AClearedRulePutsItsWindowsBack()
    {
        var looks = Looks();
        looks.Sync(Rules(new() { Opacity = 50, OnTop = true }), Open);
        looks.Sync(None, Open);
        Assert.Equal((false, (byte)255, false), (_windows[1].Layered, _windows[1].Alpha, _windows[1].Topmost));
        _later.Run(); // on top was only asked for
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void EachPartOfARuleIsChangedAndTakenBackByItself()
    {
        var looks = Looks();
        looks.Sync(Rules(new() { Opacity = 50, OnTop = true }), Open);
        looks.Sync(Rules(new() { Opacity = 80 }), Open);
        Assert.Equal((true, (byte)204, false), (_windows[1].Layered, _windows[1].Alpha, _windows[1].Topmost));
        looks.Sync(Rules(new() { OnTop = true }), Open);
        Assert.Equal((false, true), (_windows[1].Layered, _windows[1].Topmost));
    }

    [Fact]
    public void AWindowThatIsNotOnTheListNowStillLosesItsLookWithItsRule()
    {
        var looks = Looks();
        looks.Sync(Rules(new() { Opacity = 50 }), Open);
        looks.Sync(None, []); // in the notification area, or on another desktop
        Assert.False(_windows[1].Layered);
    }

    [Fact]
    public void ALookIsGivenOnceSoWhatThePersonChangesStays()
    {
        var looks = Looks();
        var rules = Rules(new() { OnTop = true });
        looks.Sync(rules, Open);
        _windows[1].Topmost = false; // the menu
        looks.Sync(rules, Open);
        Assert.False(_windows[1].Topmost);
    }

    [Fact]
    public void WhatAnAppDidItselfIsNeitherChangedNorUndone()
    {
        _windows[1].Layered = true; // its own see-through window
        _windows[1].Topmost = true;
        var looks = Looks();
        looks.Sync(Rules(new() { Opacity = 50, OnTop = true }), Open);
        Assert.Equal(LookRefusal.Layered, looks.Refusal(App));
        looks.Sync(None, Open);
        Assert.Equal((true, true, 0), (_windows[1].Layered, _windows[1].Topmost, _windows.Changes));
        Assert.Null(looks.Refusal(App));
    }

    [Theory]
    [InlineData("drawing", nameof(LookRefusal.OwnDrawing))]
    [InlineData("layered", nameof(LookRefusal.Layered))]
    [InlineData("elevated", nameof(LookRefusal.Administrator))]
    [InlineData("refuses", nameof(LookRefusal.Refused))]
    public void AnAppThatRefusesIsNotedAndLeftAlone(string why, string noted)
    {
        var window = _windows[1];
        window.OwnDrawing = why == "drawing";
        window.Layered = why == "layered";
        window.Traits = why == "elevated" ? WindowTraits.Elevated : WindowTraits.None;
        window.Refuses = why == "refuses";
        var looks = Looks();
        var told = 0;
        looks.RefusalsChanged += () => told++;

        looks.Sync(Rules(new() { Opacity = 50 }), Open);
        looks.Sync(Rules(new() { Opacity = 50 }), Open);

        Assert.Equal(noted, looks.Refusal(App).ToString());
        Assert.Equal(1, told);
        Assert.Equal(255, window.Alpha);
        Assert.False(File.Exists(Journal));
    }

    [Theory]
    [InlineData(nameof(WindowTraits.Hung))]
    [InlineData(nameof(WindowTraits.FullScreen))]
    public void AWindowThatCannotTakeItNowGetsItLater(string now)
    {
        var looks = Looks();
        _windows[1].Traits = Enum.Parse<WindowTraits>(now);
        looks.Sync(Rules(new() { Opacity = 50 }), Open);
        Assert.Equal(0, _windows.Changes);
        _windows[1].Traits = WindowTraits.None;
        looks.Sync(Rules(new() { Opacity = 50 }), Open);
        Assert.True(_windows[1].Layered);
    }

    [Fact]
    public void AWindowAnEffectIsAnimatingGetsItsLookWhenItIsShown()
    {
        var animating = (HashSet<nint>)typeof(GenieAnimator).GetField("Hiding",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.GetValue(null)!;
        const int window = 990_001; // a handle no other test hides
        _windows.All[window] = new();
        var looks = Looks();
        animating.Add(window);
        try
        {
            looks.Sync(Rules(new() { Opacity = 50 }), [new(window, "A", App)]);
            Assert.Equal(0, _windows.Changes);
        }
        finally { animating.Remove(window); }
        looks.Again(window); // what the effect says when it gives the window back
        Assert.True(_windows[window].Layered);
        looks.Again(window);
        Assert.Equal(1, _windows.Changes);
    }

    [Fact]
    public void OwnWindowsAreLeftAlone()
    {
        _windows[1].Traits = WindowTraits.Own;
        Looks().Sync(Rules(new() { Opacity = 50, OnTop = true }), Open);
        Assert.Equal(0, _windows.Changes);
    }

    [Fact]
    public void WithoutALookInTheRulesNoWindowIsEvenAsked()
    {
        _windows.All.Clear(); // any question would throw or answer "gone"
        var looks = Looks();
        looks.Sync(Rules(new() { HideFromDock = true }), Open);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void OnExitEveryWindowGoesBack()
    {
        var looks = Looks();
        looks.Sync(Rules(new() { Opacity = 50, OnTop = true }), Open);
        looks.PutBackAll();
        Assert.Equal((false, false), (_windows[1].Layered, _windows[1].Topmost));
        // Leaving the top was only asked for, and nothing waits at exit: that line goes at the next start.
        Looks().PutBackAll();
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void TheNextStartPutsBackWhatACrashLeft()
    {
        Looks().Sync(Rules(new() { Opacity = 50, OnTop = true }), Open);
        var next = Looks();
        next.PutBackAll();
        Assert.Equal((false, false), (_windows[1].Layered, _windows[1].Topmost));
        _later.Run();
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void AHandleThatIsAnotherWindowsNowIsLeftAlone()
    {
        Looks().Sync(Rules(new() { Opacity = 50 }), Open);
        _windows.All[1] = new() { Started = 2, Layered = true, Alpha = 100 };
        Looks().PutBackAll();
        Assert.Equal((true, (byte)100), (_windows[1].Layered, _windows[1].Alpha));
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void AStuckWindowStaysInTheJournalForLater()
    {
        var looks = Looks();
        looks.Sync(Rules(new() { Opacity = 50 }), Open);
        _windows[1].Traits = WindowTraits.Hung;
        looks.PutBackAll();
        Assert.True(File.Exists(Journal));
        _windows[1].Traits = WindowTraits.None;
        Looks().Sync(None, Open); // the next start, with the rule gone
        Assert.False(_windows[1].Layered);
    }

    [Fact]
    public void ADamagedJournalStopsNothing()
    {
        File.WriteAllText(Journal, "nonsense\n1 x 1\n\n1 1 9999\n");
        Looks().PutBackAll();
        Assert.Equal(0, _windows.Changes);
    }

    // ---- a request for on top is only posted (review finding 1) ----

    [Fact]
    public void AnAppThatDoesNotGoOnTopIsNotedAfterOneLook()
    {
        _windows[1].KeepsOrder = true;
        var looks = Looks();
        looks.Sync(Rules(new() { OnTop = true }), Open);
        Assert.Null(looks.Refusal(App)); // it may only be busy
        _later.Run();
        Assert.Equal(LookRefusal.Refused, looks.Refusal(App));
        Assert.Empty(_later.Due); // one look, no timer that stays
    }

    [Fact]
    public void AnAppThatGoesOnTopALittleLaterIsNotNoted()
    {
        _windows[1].Busy = true;
        var looks = Looks();
        looks.Sync(Rules(new() { OnTop = true }), Open);
        _windows[1].Arrive();
        _later.Run();
        Assert.Null(looks.Refusal(App));
    }

    [Fact]
    public void AWindowThatDoesNotLeaveTheTopStaysInTheJournal()
    {
        var looks = Looks();
        looks.Sync(Rules(new() { Opacity = 50, OnTop = true }), Open);
        _windows[1].KeepsOrder = true;
        looks.Sync(None, Open);
        _later.Run();
        Assert.True(File.Exists(Journal));
        looks.PutBackAll(); // exit
        Assert.True(File.Exists(Journal));

        _windows[1].KeepsOrder = false;
        Looks().PutBackAll(); // the next start
        _later.Run();
        Assert.False(_windows[1].Topmost);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void AWindowThatLeavesTheTopALittleLaterIsForgottenThen()
    {
        var looks = Looks();
        looks.Sync(Rules(new() { OnTop = true }), Open);
        _windows[1].Busy = true;
        looks.Sync(None, Open);
        Assert.True(File.Exists(Journal));
        _windows[1].Arrive();
        _later.Run();
        Assert.False(File.Exists(Journal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARuleSetAgainWhileTheWindowIsBusyStillHolds(bool afterACrash)
    {
        var looks = Looks();
        var rules = Rules(new() { OnTop = true });
        looks.Sync(rules, Open);
        _windows[1].Busy = true;
        if (afterACrash) (looks = Looks()).PutBackAll(); // the next start takes it back and then reads the rules
        else looks.Sync(None, Open);
        looks.Sync(rules, Open);
        _windows[1].Arrive();
        _later.Run();
        Assert.True(_windows[1].Topmost);
        looks.PutBackAll();
        Assert.False(_windows[1].Topmost);
    }

    // ---- release review finding 1: a change the program has not taken is not known ----

    [Fact]
    public void AnOpacityTheProgramHasNotTakenYetIsAskedOnceAndCountsWhenItIsTaken()
    {
        _windows[1].Stalls = true;
        var looks = Looks();
        var rules = Rules(new() { Opacity = 50 });
        looks.Sync(rules, Open);
        looks.Sync(rules, Open);
        Assert.Single(_windows[1].Styles); // nothing more is started while the program has it
        Assert.Null(looks.Refusal(App));
        Assert.Null(looks.Alpha(1));
        Assert.True(File.Exists(Journal));

        _windows[1].TakeStyle(); // no change of the window list is needed
        Assert.Equal((true, (byte)128), (_windows[1].Layered, looks.Alpha(1)));
        Assert.True(File.Exists(Journal));
    }

    [Theory]
    [InlineData(60)]
    [InlineData(0)]
    public void ARuleChangedWhileTheProgramIsBusyIsGivenAfterTheChangeBeforeIt(int then)
    {
        var looks = Looks();
        looks.Sync(Rules(new() { Opacity = 50 }), Open);
        _windows[1].Stalls = true;
        looks.Sync(Rules(new() { Opacity = 70 }), Open);
        looks.Sync(then == 0 ? None : Rules(new() { Opacity = then }), Open);
        _windows[1].TakeStyle();
        Assert.Equal(then == 0 ? ((byte)255, false) : ((byte)153, true), (_windows[1].Alpha, _windows[1].Layered));
        Assert.Equal(then != 0, File.Exists(Journal));
    }

    [Fact]
    public void ARuleSetBackWhileTheProgramIsBusyIsGivenAgain()
    {
        var looks = Looks();
        looks.Sync(Rules(new() { Opacity = 50 }), Open);
        _windows[1].Stalls = true;
        looks.Sync(Rules(new() { Opacity = 60 }), Open);
        looks.Sync(Rules(new() { Opacity = 50 }), Open);
        _windows[1].TakeStyle();
        Assert.Equal((byte)128, _windows[1].Alpha);
    }

    [Fact]
    public void AWindowThatLeavesTheListWhileItsProgramIsBusyKeepsItsRule()
    {
        _windows[1].Stalls = true;
        var looks = Looks();
        var rules = Rules(new() { Opacity = 50 });
        looks.Sync(rules, Open);
        looks.Sync(rules, []); // in the notification area now
        _windows[1].TakeStyle();
        Assert.Equal((true, (byte)128), (_windows[1].Layered, _windows[1].Alpha));
    }

    [Fact]
    public void ARefusalThatComesLaterIsNotedAndNotAskedAgain()
    {
        _windows[1].Stalls = true;
        _windows[1].Refuses = true;
        var looks = Looks();
        looks.Sync(Rules(new() { Opacity = 50 }), Open);
        _windows[1].TakeStyle();
        Assert.Equal(LookRefusal.Refused, looks.Refusal(App));
        Assert.Empty(_windows[1].Styles);
        Assert.False(File.Exists(Journal));
    }

    /// <summary>On exit nothing waits on the window thread; a thread of its own stays a short while for slow programs.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AtExitTheProcessStaysAWhileForASlowProgramAndKeepsTheLineOfOneThatDoesNotTakeIt(bool takes)
    {
        var looks = Looks();
        looks.Sync(Rules(new() { Opacity = 50 }), Open);
        _windows[1].Stalls = true;
        looks.PutBackAll();
        var stays = looks.SeeOut()!;
        Assert.False(stays.IsBackground);
        Assert.True(File.Exists(Journal));

        if (takes) _windows[1].TakeStyle();
        Assert.True(stays.Join(5000));
        Assert.Equal(!takes, File.Exists(Journal));
    }

    /// <summary>A change to see-through still on its way at exit is taken back as soon as the program has taken it.</summary>
    [Fact]
    public void AtExitASeeThroughChangeStillOnItsWayIsTakenBackOnceItLands()
    {
        var looks = Looks();
        _windows[1].Stalls = true;
        looks.Sync(Rules(new() { Opacity = 50 }), Open);
        looks.PutBackAll();
        var stays = looks.SeeOut()!;

        _windows[1].TakeStyle();

        Assert.True(stays.Join(5000));
        Assert.True(SpinWait.SpinUntil(() => !_windows[1].Layered, 5000));
        // The line leaves at once only when the window lands within the short first wait. A busy PC can be later;
        // the next start takes the line out then.
        Looks().PutBackAll();
        Assert.False(File.Exists(Journal));
    }

    [Theory]
    [InlineData("exit")]
    [InlineData("rule cleared")]
    public void ALineStaysUntilTheWindowIsKnownToBeOpaque(string cleanup)
    {
        var looks = Looks();
        looks.Sync(Rules(new() { Opacity = 50 }), Open);
        _windows[1].Stalls = true;
        if (cleanup == "exit") looks.PutBackAll();
        else looks.Sync(None, Open);
        Assert.True(File.Exists(Journal));

        _windows[1].Stalls = false;
        Looks().PutBackAll(); // the next start
        Assert.False(_windows[1].Layered);
        Assert.False(File.Exists(Journal));
    }

    // ---- release review finding 5: a request that was not taken yet must not outlive the cleanup ----

    [Theory]
    [InlineData("exit")]
    [InlineData("rule cleared")]
    public void ARequestForOnTopThatArrivesLateIsStillTakenBack(string cleanup)
    {
        _windows[1].Busy = true;
        var looks = Looks();
        looks.Sync(Rules(new() { OnTop = true }), Open);
        _later.Run(); // not taken after the short look
        if (cleanup == "exit") looks.PutBackAll();
        else looks.Sync(None, Open);
        Assert.True(File.Exists(Journal));
        _windows[1].Arrive();
        Assert.False(_windows[1].Topmost);
    }

    [Theory]
    [InlineData("next start")]
    [InlineData("rule cleared")]
    public void ALineSaysOnTopSoARemovalIsPostedBeforeItIsDropped(string cleanup)
    {
        _windows[1].Busy = true;
        Looks().Sync(Rules(new() { OnTop = true }), Open); // and the dock is killed
        var next = Looks();
        if (cleanup == "next start") next.PutBackAll();
        else next.Sync(None, Open);
        _windows[1].Arrive();
        Assert.False(_windows[1].Topmost);
    }

    /// <summary>Second check: with both requests on their way, off is also how the window reads before either has arrived.</summary>
    [Theory]
    [InlineData("exit")]
    [InlineData("rule cleared")]
    public void ALineStaysWhileTheRequestForOnTopBeforeItsRemovalMayStillArrive(string cleanup)
    {
        _windows[1].Busy = true;
        var looks = Looks();
        looks.Sync(Rules(new() { OnTop = true }), Open); // not taken yet
        if (cleanup == "exit") looks.PutBackAll();
        else looks.Sync(None, Open);
        _later.Run();
        Assert.True(File.Exists(Journal));

        _windows[1].Arrive();
        Looks().PutBackAll(); // the next start
        Assert.False(_windows[1].Topmost);
        Assert.False(File.Exists(Journal));
    }

    // ---- finding 4 ----

    [Fact]
    public void ARuleClearedWhileAnEffectHidesTheWindowIsNotGivenAfterwards()
    {
        var animating = (HashSet<nint>)typeof(GenieAnimator).GetField("Hiding",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.GetValue(null)!;
        const int window = 990_002; // a handle no other test hides
        _windows.All[window] = new();
        var looks = Looks();
        animating.Add(window);
        try
        {
            looks.Sync(Rules(new() { Opacity = 50 }), [new(window, "A", App)]);
            looks.Sync(None, [new(window, "A", App)]);
        }
        finally { animating.Remove(window); }
        looks.Again(window);
        Assert.Equal(0, _windows.Changes);
    }

    [Fact]
    public void TheOpacityDockhavenGaveIsKnown()
    {
        var looks = Looks();
        looks.Sync(Rules(new() { Opacity = 50 }), Open);
        Assert.Equal((byte)128, looks.Alpha(1));
        Assert.Null(looks.Alpha(2));
        looks.PutBackAll();
        Assert.Null(looks.Alpha(1));
    }
}

[Collection("UiText")]
public sealed class WindowStartPlaceTests : IDisposable
{
    private const string App = @"c:\dockhaven-test\placed.exe";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dh-start-" + Guid.NewGuid().ToString("N"));
    private readonly WindowMoverTests.FakeWindows _windows = new();
    private readonly FakeLooks _fakeLooks = new();
    private readonly FakeLater _later = new();
    private WindowOpacity? _looks;
    private static readonly Display[] Screen = [new(999, "B", new(0, 0, 1000, 800), true)];
    private static readonly TrackedWindow[] Here = [new(1, "Placed", App)], Gone = [];
    private static readonly AppWindowPosition LeftHalf = new(0, 0, 0.5, 1);
    private static readonly System.Windows.Int32Rect Start = new(100, 100, 800, 600), Placed = new(0, 0, 500, 800);

    public WindowStartPlaceTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, true);

    private WindowPlacement Placement(App app, Display[]? displays = null, List<nint>? applied = null) => new(app,
        new WindowMover(_windows, Path.Combine(_folder, "places.txt")), displays,
        (window, _, _) => applied?.Add(window), _looks = new WindowOpacity(_fakeLooks, Path.Combine(_folder, "looks.txt"), _later.After),
        _later.After);

    private static void WithRule(AppWindowRule rule, Action<App> test) => Sta.Run(() =>
    {
        var app = TestApplication.Ensure();
        app.Prefs.WindowRules[App] = rule;
        try { test(app); }
        finally { app.Prefs.WindowRules.Remove(App); }
    });

    [Fact]
    public void ANewWindowIsPutInItsSavedPlaceOnce() => WithRule(new() { Position = LeftHalf }, app =>
    {
        var placement = Placement(app, Screen);
        placement.TrackWindows(Here);
        Assert.Equal(Placed, _windows[1].Bounds);

        _windows[1].Bounds = Start; // the person
        placement.TrackWindows(Gone);
        placement.TrackWindows(Here);
        Assert.Equal(Start, _windows[1].Bounds);
    });

    [Fact]
    public void WhatIsOpenWhenTheDockStartsGetsItsLookAndStaysWhereItIs() => WithRule(new() { Position = LeftHalf, Opacity = 60 }, app =>
    {
        var placement = Placement(app);
        placement.TrackWindows(Here); // the tracker tells of them before the displays are read
        Assert.False(_fakeLooks[1].Layered);
        placement.Start(Screen, Here);
        Assert.True(_fakeLooks[1].Layered);
        placement.TrackWindows(Gone); // another virtual desktop, and back
        placement.TrackWindows(Here);
        Assert.Equal(Start, _windows[1].Bounds);
    });

    [Fact]
    public void WhatIsOpenOnAnotherDesktopWhenTheDockStartsStaysToo() => WithRule(new() { Position = LeftHalf }, app =>
    {
        var placement = Placement(app);
        placement.Start(Screen, Gone, [1]);
        placement.TrackWindows(Here);
        Assert.Equal(Start, _windows[1].Bounds);
    });

    [Fact]
    public void ADisplayRuleDoesNotMoveWhatIsOpenWhenTheDockStarts() => WithRule(new() { Display = "B", Maximize = true }, app =>
    {
        var applied = new List<nint>();
        var placement = Placement(app, applied: applied);
        placement.Start(Screen, Here);
        Assert.Empty(applied);
        placement.TrackWindows([Here[0], new(2, "Placed", App)]); // one that opens now
        Assert.Equal([2], applied);
    });

    [Fact]
    public void ARuleForADisplayThatIsAwayUsesTheOneTheWindowOpensOn() => WithRule(new() { Display = "gone", Position = LeftHalf }, app =>
    {
        Placement(app, Screen).TrackWindows(Here);
        Assert.Equal(Placed, _windows[1].Bounds);
    });

    [Fact]
    public void AClearedPlaceGoesBackWhenTheWindowComesOutOfTheTray() => WithRule(new() { Position = LeftHalf }, app =>
    {
        var placement = Placement(app, Screen);
        placement.TrackWindows(Here);
        _windows[1].Traits = WindowTraits.Hidden;
        placement.TrackWindows(Gone);
        app.Prefs.WindowRules.Remove(App);
        placement.NotifyRulesChanged();
        Assert.Equal(Placed, _windows[1].Bounds);

        _windows[1].Traits = WindowTraits.None;
        placement.TrackWindows(Here);
        Assert.Equal(Start, _windows[1].Bounds);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWindowThatDoesNotAnswerYetKeepsItsTurn(bool byTheShortLook) => WithRule(new() { Position = LeftHalf }, app =>
    {
        _windows[1].AnswersAfter = 1000;
        var placement = Placement(app, Screen);
        placement.TrackWindows(Here);
        Assert.Equal(Start, _windows[1].Bounds);
        Assert.Null(_looks!.Refusal(App));

        _windows[1].AnswersAfter = 0;
        if (byTheShortLook) _later.Run();
        else placement.TrackWindows(Here);
        Assert.Equal(Placed, _windows[1].Bounds);
        Assert.Null(_looks.Refusal(App));
    });

    [Fact]
    public void AWindowThatNeverAnswersIsGivenUpAndNoted() => WithRule(new() { Position = LeftHalf }, app =>
    {
        _windows[1].AnswersAfter = 1000;
        var placement = Placement(app, Screen);
        placement.TrackWindows(Here);
        for (var change = 0; change < 5; change++) placement.TrackWindows(Here);
        Assert.Equal(LookRefusal.Place, _looks!.Refusal(App));
        _windows[1].AnswersAfter = 0;
        placement.TrackWindows(Here);
        Assert.Equal(Start, _windows[1].Bounds); // too late to move it under the person's hands
    });

    [Fact]
    public void AWindowThatRejectsTheMoveHasItsNote() => WithRule(new() { Position = LeftHalf }, app =>
    {
        _windows[1].Refuses = true;
        Placement(app, Screen).TrackWindows(Here);
        Assert.Null(_looks!.Refusal(App)); // it may only be slow
        _later.Run();
        Assert.Equal(LookRefusal.Place, _looks.Refusal(App));
        Assert.Empty(_later.Due);
    });

    [Fact]
    public void AMoveTriedByTheShortLookIsNotJudgedAtOnce() => WithRule(new() { Position = LeftHalf }, app =>
    {
        _windows[1].AnswersAfter = 1000;
        Placement(app, Screen).TrackWindows(Here);
        _windows[1].AnswersAfter = 0;
        _windows[1].Refuses = true; // for now
        _later.Run();
        Assert.Null(_looks!.Refusal(App));
        _windows[1].Bounds = Placed;
        _later.Run();
        Assert.Null(_looks.Refusal(App));
    });

    [Fact]
    public void AWindowThatMovesALittleLaterHasNoNote() => WithRule(new() { Position = LeftHalf }, app =>
    {
        _windows[1].Refuses = true;
        Placement(app, Screen).TrackWindows(Here);
        _windows[1].Bounds = Placed; // the program got to it
        _later.Run();
        Assert.Null(_looks!.Refusal(App));
    });

    [Fact]
    public void AnOpenMaximizedRuleGoesBeforeASavedPlace() => WithRule(new() { Display = "B", Maximize = true, Position = LeftHalf }, app =>
    {
        var applied = new List<nint>();
        Placement(app, Screen, applied).TrackWindows(Here);
        Assert.Equal([1], applied);
        Assert.Equal(Start, _windows[1].Bounds);
    });

    [Fact]
    public void AClearedPlaceGoesBack() => WithRule(new() { Position = LeftHalf, Opacity = 60 }, app =>
    {
        var placement = Placement(app, Screen);
        placement.TrackWindows(Here);
        app.Prefs.WindowRules[App] = new() { Opacity = 60 };
        placement.NotifyRulesChanged();
        Assert.Equal(Start, _windows[1].Bounds);
        Assert.True(_fakeLooks[1].Layered);

        app.Prefs.WindowRules.Remove(App);
        placement.NotifyRulesChanged();
        Assert.False(_fakeLooks[1].Layered); // the open window was asked for by nobody since: it is known from before
    });

    [Fact]
    public void AnotherAppsPlaceStaysWhenOneIsCleared() => WithRule(new() { Position = LeftHalf }, app =>
    {
        const string other = @"c:\dockhaven-test\other.exe";
        app.Prefs.WindowRules[other] = new() { Position = new(0.5, 0, 0.5, 1) };
        try
        {
            var placement = Placement(app, Screen);
            placement.TrackWindows([Here[0], new(2, "Other", other)]);
            app.Prefs.WindowRules.Remove(App);
            placement.NotifyRulesChanged();
            Assert.Equal(Start, _windows[1].Bounds);
            Assert.Equal(new System.Windows.Int32Rect(500, 0, 500, 800), _windows[2].Bounds);
        }
        finally { app.Prefs.WindowRules.Remove(other); }
    });

    [Fact]
    public void AWindowOfAFixedSizeIsMovedButNotStretched() => WithRule(new() { Position = new(0.5, 0.5, 0.5, 0.5) }, app =>
    {
        _windows[1].FixedSize = true;
        Placement(app, Screen).TrackWindows(Here);
        Assert.Equal(new System.Windows.Int32Rect(500, 400, 800, 600), _windows[1].Bounds);
    });
}

/// <summary>The real calls, Dockhaven Recovery and the minimize effect, on windows of the test that are far off every display.</summary>
[Collection(Timed.Name)]
public sealed class NativeLooksTests
{
    /// <summary>A window of the test on a thread of its own, as another program's window is.</summary>
    private sealed class OwnThreadWindow : IDisposable
    {
        private readonly Thread _thread;
        private Dispatcher _dispatcher = null!;
        internal nint Handle { get; private set; }

        /// <summary>A plain Windows window, or a WPF one with a class style.</summary>
        internal OwnThreadWindow(bool wpf = false, int classStyle = 0)
        {
            using var ready = new ManualResetEventSlim();
            _thread = new Thread(() =>
            {
                const int style = 0x10CF0000 /* overlapped, visible */;
                const int extended = 0x08000080 /* no activate, tool window */;
                using var source = wpf ? new HwndSource(new HwndSourceParameters("look test")
                {
                    WindowClassStyle = classStyle, WindowStyle = style, ExtendedWindowStyle = extended,
                    PositionX = -6000, PositionY = -6000, Width = 320, Height = 240
                }) : null;
                Handle = source?.Handle
                    ?? CreateWindowEx(extended, "Static", "look test", style, -6000, -6000, 320, 240, 0, 0, 0, 0);
                _dispatcher = Dispatcher.CurrentDispatcher;
                ready.Set();
                Dispatcher.Run();
                if (source is null) DestroyWindow(Handle);
            }) { IsBackground = true };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            ready.Wait();
        }

        /// <summary>The window stays on top from now on, whatever is asked of it.</summary>
        internal void KeepOnTop() => _dispatcher.Invoke(() =>
        {
            HwndSource.FromHwnd(Handle)!.AddHook(Refuse);
            SetWindowPos(Handle, -2, 0, 0, 0, 0, 0x13 /* no size, no move, no activate */); // once now, so it is compiled when asked
        });

        private static nint Refuse(nint window, int message, nint w, nint l, ref bool handled)
        {
            // WM_WINDOWPOSCHANGING: the window it is to go after is the second handle. -1 is "on top".
            if (message == 0x46) Marshal.WriteIntPtr(l, IntPtr.Size, -1);
            return 0;
        }

        /// <summary>The program answers, and then stops inside the change of its style until <paramref name="release"/>.</summary>
        internal void StallOnStyleChange(ManualResetEventSlim release) => _dispatcher.Invoke(() =>
        {
            if (HwndSource.FromHwnd(Handle) is { } source)
            {
                source.AddHook((nint window, int message, nint w, nint l, ref bool handled) =>
                {
                    if (message == 0x7C /* WM_STYLECHANGING */) release.Wait(5000);
                    return 0;
                });
                return;
            }
            // A plain window: one that can be layered from outside, which a WPF window undoes.
            nint before = 0;
            _stall = (window, message, w, l) =>
            {
                if (message == 0x7C) release.Wait(5000);
                return CallWindowProc(before, window, message, w, l);
            };
            before = SetWindowLongPtr(Handle, -4 /* GWLP_WNDPROC */, Marshal.GetFunctionPointerForDelegate(_stall));
        });

        private delegate nint WindowProc(nint window, int message, nint w, nint l);
        private WindowProc? _stall;
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
        [DllImport("user32.dll", EntryPoint = "CallWindowProcW")] private static extern nint CallWindowProc(nint before, nint window, int message, nint w, nint l);

        /// <summary>Waits until the window has taken what was posted to it.</summary>
        internal void Settle() => _dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

        public void Dispose()
        {
            _dispatcher.InvokeShutdown();
            _thread.Join();
        }
    }

    /// <summary>The answer of a change of a window of the test's own, whose program takes it at once.</summary>
    private static bool Done(Task<bool> change)
    {
        Assert.True(change.Wait(5000));
        return change.Result;
    }

    private static byte Visible(nint window)
    {
        Assert.True(GetLayeredWindowAttributes(window, out _, out var alpha, out var flags));
        Assert.Equal(2u, flags);
        return alpha;
    }

    [Fact]
    public void AWindowIsMadeSeeThroughAndPutOnTopAndBack()
    {
        using var window = new OwnThreadWindow();
        var looks = new NativeLooks();
        Assert.False(looks.Layered(window.Handle));
        Assert.False(looks.Topmost(window.Handle));
        Assert.False(looks.OwnDrawing(window.Handle));

        Assert.True(Done(looks.SetAlpha(window.Handle, 77)));
        Assert.True(looks.SetTopmost(window.Handle, true));
        window.Settle();
        Assert.True(looks.Layered(window.Handle));
        Assert.Equal(77, Visible(window.Handle));
        Assert.True(looks.Topmost(window.Handle));
        Assert.True(Done(looks.SetAlpha(window.Handle, 200)));
        Assert.Equal(200, Visible(window.Handle));

        Assert.True(Done(looks.Opaque(window.Handle)));
        Assert.True(looks.SetTopmost(window.Handle, false));
        window.Settle();
        Assert.False(looks.Layered(window.Handle));
        Assert.False(looks.Topmost(window.Handle));
        Assert.True(Done(looks.Opaque(window.Handle))); // nothing to take back
    }

    [Theory]
    [InlineData(0x20 /* CS_OWNDC */)]
    [InlineData(0x40 /* CS_CLASSDC */)]
    public void AWindowWithItsOwnDrawingContextIsSeenAsSuch(int classStyle)
    {
        using var window = new OwnThreadWindow(wpf: true, classStyle);
        Assert.True(new NativeLooks().OwnDrawing(window.Handle));
    }

    /// <summary>A WPF window takes the see-through setting away again as it is given: the app is one that refuses.</summary>
    [Fact]
    public void AWindowThatDoesNotTakeItIsReportedAsRefusing()
    {
        using var window = new OwnThreadWindow(wpf: true);
        var looks = new NativeLooks();
        Assert.False(Done(looks.SetAlpha(window.Handle, 120)));
        Assert.False(looks.Layered(window.Handle));
    }

    /// <summary>Release review finding 1: the style write waits for the program; the dock must not, also not for a short while.</summary>
    [Fact]
    public void AProgramThatStallsInTheStyleChangeDoesNotHoldTheDock()
    {
        using var release = new ManualResetEventSlim();
        using var window = new OwnThreadWindow(wpf: true);
        window.StallOnStyleChange(release);
        var looks = new NativeLooks();
        Task<bool> made;
        try
        {
            var watch = Stopwatch.StartNew();
            made = looks.SetAlpha(window.Handle, 120);
            Assert.InRange(watch.ElapsedMilliseconds, 0, 100);
            Assert.False(made.IsCompleted);

            using var other = new OwnThreadWindow();
            Assert.True(Done(looks.SetAlpha(other.Handle, 77))); // another program is not held up
        }
        finally { release.Set(); }
        Done(made);
        window.Settle();
        Assert.True(Done(looks.Opaque(window.Handle)));
        Assert.False(looks.Layered(window.Handle));
    }

    [Fact]
    public void StalledProgramsNeverHoldMoreThanEightThreadsAndTheRestWaitsItsTurn()
    {
        using var release = new ManualResetEventSlim();
        var looks = new NativeLooks();
        var started = 0;
        var watch = Stopwatch.StartNew();
        var changes = Enumerable.Range(0, NativeLooks.Writers + 4).Select(_ => looks.Write(() =>
        {
            Interlocked.Increment(ref started);
            return release.Wait(10000);
        })).ToArray();
        try
        {
            Assert.InRange(watch.ElapsedMilliseconds, 0, 1000); // asking for one more does not wait either
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref started) >= NativeLooks.Writers, 5000));
            Thread.Sleep(100);
            Assert.Equal(NativeLooks.Writers, Volatile.Read(ref started));
        }
        finally { release.Set(); }
        Assert.All(changes, change => Assert.True(Done(change)));
    }

    [Fact]
    public void RecoveryKeepsTheLineOfAWindowThatDoesNotLeaveTheTop()
    {
        var folder = Path.Combine(Path.GetTempPath(), "dh-looks-recovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            using var window = new OwnThreadWindow(wpf: true);
            var looks = new NativeLooks();
            Assert.True(looks.SetTopmost(window.Handle, true));
            window.Settle();
            window.KeepOnTop();
            var journal = Path.Combine(folder, WindowOpacity.JournalName);
            var line = $"{window.Handle} {looks.Identify(window.Handle)!.Value.Started} 2";
            File.WriteAllLines(journal, [line]);

            Recovery(folder).Invoke(null, [journal]);
            window.Settle();

            Assert.True(looks.Topmost(window.Handle));
            Assert.Equal([line], File.ReadAllLines(journal));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void RecoveryIsNotHeldByAProgramThatStallsInTheStyleChange()
    {
        var folder = Path.Combine(Path.GetTempPath(), "dh-looks-recovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        using var release = new ManualResetEventSlim();
        try
        {
            using var window = new OwnThreadWindow();
            var looks = new NativeLooks();
            Assert.True(Done(looks.SetAlpha(window.Handle, 90)));
            var journal = Path.Combine(folder, WindowOpacity.JournalName);
            var line = $"{window.Handle} {looks.Identify(window.Handle)!.Value.Started} 1";
            File.WriteAllLines(journal, [line]);
            var recovery = Recovery(folder);
            window.StallOnStyleChange(release);
            try
            {
                var watch = Stopwatch.StartNew();
                recovery.Invoke(null, [journal]);
                Assert.InRange(watch.ElapsedMilliseconds, 0, 2000);
                Assert.Equal([line], File.ReadAllLines(journal));
            }
            finally { release.Set(); }
            window.Settle();
        }
        finally { Directory.Delete(folder, true); }
    }

    /// <summary>The minimize effect runs, the dock is killed, Recovery is used, the dock starts again.</summary>
    [Fact]
    public void AfterRecoveryTheNextStartDoesNotPutTheSeeThroughSettingBack() => Sta.Run(() =>
    {
        var folder = Path.Combine(Path.GetTempPath(), "dh-looks-recovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        using var window = new OwnThreadWindow();
        using var genie = new GenieAnimator { OwnAlpha = _ => 102 };
        object?[] arguments = [window.Handle, 0];
        try
        {
            var journal = Path.Combine(folder, WindowOpacity.JournalName);
            var dock = new WindowOpacity(new NotOurs(new NativeLooks()), journal);
            dock.Sync(new Dictionary<string, AppWindowRule> { ["a.exe"] = new() { Opacity = 40 } }, [new(window.Handle, "A", "a.exe")]);
            Assert.True((bool)typeof(GenieAnimator).GetMethod("TryHide", hidden)!.Invoke(genie, arguments)!);

            Recovery(folder).Invoke(null, [journal]); // the dock is gone, its journal of the effect stays
            GenieRecovery.RecoverAfterCrash();

            Assert.False(new NativeLooks().Layered(window.Handle)); // layered without a setting, it could not be seen at all
        }
        finally
        {
            typeof(GenieAnimator).GetMethod("Reveal", hidden)!.Invoke(genie, arguments); // takes it off the list of hidden windows
            Directory.Delete(folder, true);
        }
    });

    /// <summary>The next start with the Genie journal alone: the window can be seen, and the look journal takes the rest back.</summary>
    [Fact]
    public void TheNextStartShowsASeeThroughWindowTheEffectHadHidden() => Sta.Run(() =>
    {
        const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        using var window = new OwnThreadWindow();
        using var genie = new GenieAnimator { OwnAlpha = _ => 102 };
        object?[] arguments = [window.Handle, 0];
        var looks = new NativeLooks();
        Assert.True(Done(looks.SetAlpha(window.Handle, 102)));
        try
        {
            Assert.True((bool)typeof(GenieAnimator).GetMethod("TryHide", hidden)!.Invoke(genie, arguments)!);
            GenieRecovery.RecoverAfterCrash();
            Assert.Equal(255, Visible(window.Handle));
        }
        finally { typeof(GenieAnimator).GetMethod("Reveal", hidden)!.Invoke(genie, arguments); }
    });

    [Fact]
    public void RecoveryPutsBackTheLooksTheDocksJournalHolds()
    {
        var folder = Path.Combine(Path.GetTempPath(), "dh-looks-recovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            using var window = new OwnThreadWindow();
            var journal = Path.Combine(folder, WindowOpacity.JournalName);
            var dock = new WindowOpacity(new NotOurs(new NativeLooks()), journal);
            var rules = new Dictionary<string, AppWindowRule> { ["a.exe"] = new() { Opacity = 40, OnTop = true } };
            dock.Sync(rules, [new(window.Handle, "A", "a.exe")]);
            window.Settle();
            Assert.Equal(102, Visible(window.Handle));
            // A window that is gone: its line must not be in the way.
            File.AppendAllText(journal, "1 1 3" + Environment.NewLine);

            Recovery(folder).Invoke(null, [journal]);
            window.Settle();

            var looks = new NativeLooks();
            Assert.False(looks.Layered(window.Handle));
            Assert.False(looks.Topmost(window.Handle));
            Assert.False(File.Exists(journal));
        }
        finally { Directory.Delete(folder, true); }
    }

    /// <summary>Release review finding 7: a record that cannot be true changes nothing.</summary>
    [Theory]
    [InlineData("{0} {1} 7")]  // no such flags
    [InlineData("{0} 0 3")]    // no program starts at 0: that is what a failed look-up reads
    [InlineData("{0} -1 3")]
    public void RecoveryRefusesALookRecordThatCannotBeTrue(string record)
    {
        var folder = Path.Combine(Path.GetTempPath(), "dh-looks-recovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var recovery = Recovery(folder);
        var start = recovery.DeclaringType!.GetField("StartOf", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        try
        {
            using var window = new OwnThreadWindow();
            var looks = new NativeLooks();
            Assert.True(Done(looks.SetAlpha(window.Handle, 90)));
            var started = looks.Identify(window.Handle)!.Value.Started;
            // The look-up fails for the record of start 0: it must not match that.
            if (record.Contains(" 0 ")) start.SetValue(null, (Func<nint, long>)(_ => 0));
            var journal = Path.Combine(folder, WindowOpacity.JournalName);
            File.WriteAllLines(journal, [string.Format(record, window.Handle, started)]);

            recovery.Invoke(null, [journal]);

            Assert.Equal(90, Visible(window.Handle));
            Assert.False(File.Exists(journal));
        }
        finally { Directory.Delete(folder, true); }
    }

    /// <summary>The compiler Windows ships, as for the released Recovery.</summary>
    private static System.Reflection.MethodInfo Recovery(string folder)
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root!, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        var library = Path.Combine(Path.GetTempPath(), "dh-looks-build-" + Guid.NewGuid().ToString("N") + ".dll"); // stays: it is loaded
        var compiler = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
        using var run = Process.Start(new ProcessStartInfo(compiler,
            $"/nologo /warnaserror /target:library /reference:System.Windows.Forms.dll \"/out:{library}\" \"{Path.Combine(root!, "Recovery", "Recovery.cs")}\"")
            { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var output = run.StandardOutput.ReadToEnd();
        run.WaitForExit();
        Assert.True(run.ExitCode == 0, output);
        return System.Reflection.Assembly.LoadFrom(library).GetType("Recovery")!
            .GetMethod("RestoreLooks", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
    }

    /// <summary>The real calls, without the one thing that is true of a test window: it belongs to this program.</summary>
    private sealed class NotOurs(IWindowLooks real) : IWindowLooks
    {
        public WindowId? Identify(nint window) => real.Identify(window);
        public WindowTraits Traits(nint window) => real.Traits(window) & ~(WindowTraits.Own | WindowTraits.Elevated);
        public bool Layered(nint window) => real.Layered(window);
        public bool OwnDrawing(nint window) => real.OwnDrawing(window);
        public bool Topmost(nint window) => real.Topmost(window);
        public Task<bool> SetAlpha(nint window, byte alpha) => Taken(real.SetAlpha(window, alpha));
        public Task<bool> Opaque(nint window) => Taken(real.Opaque(window));
        /// <summary>The tests that use this go on at once.</summary>
        private static Task<bool> Taken(Task<bool> change) => Task.FromResult(Done(change));
        public bool SetTopmost(nint window, bool on) => real.SetTopmost(window, on);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheMinimizeEffectHidesAWindowDockhavenMadeSeeThroughAndGivesItsOpacityBack(bool dockhavens) => Sta.Run(() =>
    {
        using var window = new OwnThreadWindow();
        var looks = new NativeLooks();
        Assert.True(Done(looks.SetAlpha(window.Handle, 120)));
        const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        using var genie = new GenieAnimator { OwnAlpha = handle => dockhavens && handle == window.Handle ? (byte)120 : null };
        object?[] arguments = [window.Handle, 0];

        var taken = (bool)typeof(GenieAnimator).GetMethod("TryHide", hidden)!.Invoke(genie, arguments)!;

        Assert.Equal(dockhavens, taken); // a program's own see-through window is left alone
        Assert.Equal(dockhavens ? 0 : 120, Visible(window.Handle));
        if (!taken) return;
        typeof(GenieAnimator).GetMethod("Reveal", hidden)!.Invoke(genie, arguments);
        Assert.Equal(120, Visible(window.Handle));
        Assert.True(looks.Layered(window.Handle));
    });

    /// <summary>Second check: a change of its style that is still on its way would write over the animation.</summary>
    [Fact]
    public void TheMinimizeEffectLeavesAWindowWithAPendingChangeAlone() => Sta.Run(() =>
    {
        using var window = new OwnThreadWindow();
        var looks = new NativeLooks();
        using var genie = new GenieAnimator { OwnAlpha = _ => 120, Writing = handle => handle == window.Handle };
        object?[] arguments = [window.Handle, 0];

        var hide = typeof(GenieAnimator).GetMethod("TryHide", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

        Assert.False((bool)hide.Invoke(genie, arguments)!);
        Assert.False(looks.Layered(window.Handle));
    });

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLayeredWindowAttributes(nint window, out uint key, out byte alpha, out uint flags);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(int extended, string name, string title, int style, int x, int y, int width, int height, nint parent, nint menu, nint module, nint parameter);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}

[Collection("UiText")]
public sealed class WindowRulesSettingsPageTests
{
    private const string App = @"c:\apps\notes.exe", Other = @"c:\apps\paint.exe";

    private sealed class Page
    {
        internal readonly Dictionary<string, AppWindowRule> Rules = new(StringComparer.OrdinalIgnoreCase);
        internal List<(string Key, string Name)> Open = [(Other, "paint")];
        internal (AppWindowPosition, string)? Here;
        internal LookRefusal? Refused;
        internal int Saves;
        internal readonly StackPanel Panel = new();
        internal readonly Action Refresh;

        internal Page(AppWindowRule? saved = null)
        {
            if (saved is not null) Rules[App] = saved;
            Refresh = SettingsWindow.WindowRulesControls(Panel, () => Rules,
                (key, rule) => { Saves++; AppRules.Set(Rules, key, rule); }, () => Open, _ => Here, _ => Refused);
        }

        internal T Named<T>(string name, string app = "notes") where T : FrameworkElement =>
            Assert.Single(All<T>(), control => AutomationProperties.GetName(control) == UiText.Get(name) + ", " + app);
        internal List<T> All<T>() where T : DependencyObject => Walk(Panel).OfType<T>().ToList();
        internal void Press(string name) => Named<Button>(name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        internal List<string> Shown() => All<TextBlock>().Where(text => text.Visibility == Visibility.Visible).Select(text => text.Text).ToList();

        private static IEnumerable<DependencyObject> Walk(DependencyObject node) =>
            LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>().SelectMany(Walk).Prepend(node);
    }

    [Fact]
    public void EveryRuleIsListedWithItsControls() => Sta.Run(() =>
    {
        Assert.NotNull(FeaturePages.ById("WindowRules")!.Builder);
        var page = new Page(new() { Opacity = 45, OnTop = true, HideFromDock = true });
        var opacity = page.Named<ComboBox>("WindowRules_Opacity");
        Assert.Equal(45, ((ComboBoxItem)opacity.SelectedItem).Tag); // a value from a hand-edited file is shown as it is
        Assert.True(page.Named<CheckBox>("AlwaysOnTop").IsChecked);
        Assert.Contains(page.Shown(), text => text.Contains(UiText.Get("AppRuleHideFromDock")));
        Assert.Equal(0, page.Saves);
    });

    [Fact]
    public void WhatIsChosenIsSavedAndWhatItDoesNotShowStays() => Sta.Run(() =>
    {
        var page = new Page(new() { HideFromDock = true });
        var opacity = page.Named<ComboBox>("WindowRules_Opacity");
        opacity.SelectedItem = opacity.Items.Cast<ComboBoxItem>().Single(item => (int)item.Tag == 70);
        page.Named<CheckBox>("AlwaysOnTop").IsChecked = true;
        Assert.Equal(new AppWindowRule(HideFromDock: true) { Opacity = 70, OnTop = true }, page.Rules[App]);

        opacity.SelectedIndex = 0; // 100 percent
        page.Named<CheckBox>("AlwaysOnTop").IsChecked = false;
        Assert.Equal(new AppWindowRule(HideFromDock: true), page.Rules[App]);
    });

    [Fact]
    public void TheStartingPlaceIsWhereTheWindowIsNow() => Sta.Run(() =>
    {
        var page = new Page(new() { Maximize = true, Display = "A" });
        page.Press("WindowRules_SavePlace");
        Assert.Contains(UiText.Get("WindowRules_NoWindow"), page.Shown());
        Assert.Equal(0, page.Saves);

        page.Here = (new(0, 0, 0.5, 1), "B");
        page.Press("WindowRules_SavePlace");
        Assert.Equal(new AppWindowRule("B") { Position = new(0, 0, 0.5, 1) }, page.Rules[App]);
        Assert.DoesNotContain(UiText.Get("WindowRules_NoWindow"), page.Shown());

        page.Press("WindowRules_ForgetPlace");
        Assert.False(page.Rules.ContainsKey(App));
        Assert.NotNull(page.Named<ComboBox>("WindowRules_Opacity")); // the line stays, so the keyboard does not lose its place
    });

    [Fact]
    public void AnOpenAppIsAddedAndARuleIsRemoved() => Sta.Run(() =>
    {
        var page = new Page(new() { OnTop = true });
        var add = Assert.Single(page.All<ComboBox>(), list => AutomationProperties.GetName(list) == UiText.Get("WindowRules_Add"));
        add.SelectedIndex = 0; // the arrow keys do this on a closed list, so it adds nothing
        Assert.Single(page.All<Button>(), button => AutomationProperties.GetName(button).StartsWith(UiText.Get("WindowRules_Remove")));
        Assert.Single(page.All<Button>(), button => Equals(button.Content, UiText.Get("WindowRules_AddButton")))
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Equal(0, page.Saves); // nothing is chosen for it yet
        page.Named<CheckBox>("AlwaysOnTop", "paint").IsChecked = true;
        Assert.True(page.Rules[Other].OnTop);

        page.Press("WindowRules_Remove");
        Assert.False(page.Rules.ContainsKey(App));
        Assert.DoesNotContain(page.All<TextBlock>(), text => text.Text == "notes");
    });

    [Fact]
    public void TwoAppsOfTheSameNameAreToldApart() => Sta.Run(() =>
    {
        var page = new Page(new() { OnTop = true });
        page.Rules[@"c:\one\tool.exe"] = new() { OnTop = true };
        page.Open = [(@"c:\two\tool.exe", "tool"), (@"c:\three\tool.exe", "tool")];
        page.Refresh();

        var add = Assert.Single(page.All<ComboBox>(), list => AutomationProperties.GetName(list) == UiText.Get("WindowRules_Add"));
        var offered = add.Items.Cast<ComboBoxItem>().Select(item => (string)item.Content).ToList();
        Assert.Equal([@"tool (c:\two)", @"tool (c:\three)"], offered);

        add.SelectedIndex = 0;
        Assert.Single(page.All<Button>(), button => Equals(button.Content, UiText.Get("WindowRules_AddButton")))
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.NotNull(page.Named<CheckBox>("AlwaysOnTop", @"tool (c:\one)")); // the line that was there, too
        Assert.NotNull(page.Named<CheckBox>("AlwaysOnTop", @"tool (c:\two)"));
        Assert.Contains(page.Shown(), text => text == @"tool (c:\one)");
        Assert.NotNull(page.Named<CheckBox>("AlwaysOnTop")); // a name of its own stays short
    });

    [Fact]
    public void AnAppThatRefusesHasItsNoteAndChangesFromElsewhereAreShown() => Sta.Run(() =>
    {
        var page = new Page(new() { Opacity = 50 });
        var opacity = page.Named<ComboBox>("WindowRules_Opacity");
        page.Refused = LookRefusal.Administrator;
        page.Rules[App] = new() { Opacity = 80 };
        page.Rules[Other] = new() { OnTop = true };
        page.Refresh();
        Assert.Contains(UiText.Get("WindowRules_RefusedAdmin"), page.Shown());
        Assert.Same(opacity, page.Named<ComboBox>("WindowRules_Opacity"));
        Assert.Equal(80, ((ComboBoxItem)opacity.SelectedItem).Tag);
        Assert.True(page.Named<CheckBox>("AlwaysOnTop", "paint").IsChecked);
        Assert.Equal(0, page.Saves);
    });
}
