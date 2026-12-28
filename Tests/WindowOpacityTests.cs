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
                const int style = 0x10CF0000 /* overlapped, visible */, extended = 0x08000080 /* no activate, tool window */;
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

        /// <summary>Waits until the window has taken what was posted to it.</summary>
        internal void Settle() => _dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

        public void Dispose()
        {
            _dispatcher.InvokeShutdown();
            _thread.Join();
        }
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

        Assert.True(looks.SetAlpha(window.Handle, 77));
        Assert.True(looks.SetTopmost(window.Handle, true));
        window.Settle();
        Assert.True(looks.Layered(window.Handle));
        Assert.Equal(77, Visible(window.Handle));
        Assert.True(looks.Topmost(window.Handle));
        Assert.True(looks.SetAlpha(window.Handle, 200));
        Assert.Equal(200, Visible(window.Handle));

        Assert.True(looks.Opaque(window.Handle));
        Assert.True(looks.SetTopmost(window.Handle, false));
        window.Settle();
        Assert.False(looks.Layered(window.Handle));
        Assert.False(looks.Topmost(window.Handle));
        Assert.True(looks.Opaque(window.Handle)); // nothing to take back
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
        Assert.False(looks.SetAlpha(window.Handle, 120));
        Assert.False(looks.Layered(window.Handle));
    }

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
        public bool SetAlpha(nint window, byte alpha) => real.SetAlpha(window, alpha);
        public bool Opaque(nint window) => real.Opaque(window);
        public bool SetTopmost(nint window, bool on) => real.SetTopmost(window, on);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheMinimizeEffectHidesAWindowDockhavenMadeSeeThroughAndGivesItsOpacityBack(bool dockhavens) => Sta.Run(() =>
    {
        using var window = new OwnThreadWindow();
        var looks = new NativeLooks();
        Assert.True(looks.SetAlpha(window.Handle, 120));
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

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLayeredWindowAttributes(nint window, out uint key, out byte alpha, out uint flags);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(int extended, string name, string title, int style, int x, int y, int width, int height, nint parent, nint menu, nint module, nint parameter);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DestroyWindow(nint window);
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
