using System.IO;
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
    public bool SetAlpha(nint window, byte alpha) => Change(window, w => (w.Layered, w.Alpha) = (true, alpha));
    public bool Opaque(nint window) => Change(window, w => (w.Layered, w.Alpha) = (false, 255));
    public bool SetTopmost(nint window, bool on) => Change(window, w => w.Topmost = on);

    private bool Change(nint window, Action<Window> change)
    {
        Changing?.Invoke();
        if (All[window].Refuses) return false;
        Changes++;
        change(All[window]);
        return true;
    }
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

    private WindowOpacity Looks() => new(_windows, Journal);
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
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void TheNextStartPutsBackWhatACrashLeft()
    {
        Looks().Sync(Rules(new() { Opacity = 50, OnTop = true }), Open);
        var next = Looks();
        next.PutBackAll();
        Assert.Equal((false, false), (_windows[1].Layered, _windows[1].Topmost));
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
    private static readonly Display[] Screen = [new(999, "B", new(0, 0, 1000, 800), true)];
    private static readonly TrackedWindow[] Here = [new(1, "Placed", App)], Gone = [];
    private static readonly AppWindowPosition LeftHalf = new(0, 0, 0.5, 1);
    private static readonly System.Windows.Int32Rect Start = new(100, 100, 800, 600), Placed = new(0, 0, 500, 800);

    public WindowStartPlaceTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, true);

    private WindowPlacement Placement(App app, Display[]? displays = null, List<nint>? applied = null) => new(app,
        new WindowMover(_windows, Path.Combine(_folder, "places.txt")), displays,
        (window, _, _) => applied?.Add(window), new WindowOpacity(_fakeLooks, Path.Combine(_folder, "looks.txt")));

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
    public void WhatIsOpenWhenTheDockStartsGetsItsRulesToo() => WithRule(new() { Display = "B", Opacity = 60 }, app =>
    {
        var applied = new List<nint>();
        var placement = Placement(app, applied: applied);
        placement.TrackWindows(Here); // the tracker tells of them before the displays are read
        Assert.Empty(applied);
        placement.Start(Screen, Here);
        Assert.Equal([1], applied);
        Assert.True(_fakeLooks[1].Layered);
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
