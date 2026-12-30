using System.IO;
using System.Windows;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>Windows go back to where they were the last time the same displays were connected. No test touches a display of this PC.</summary>
public sealed class DisplaySetupTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dh-setups-" + Guid.NewGuid().ToString("N"));
    private readonly Desk _desk = new();
    private readonly WindowMover _mover;
    private readonly DisplayMemory _memory;

    public DisplaySetupTests()
    {
        Directory.CreateDirectory(_folder);
        _mover = new(_desk, Path.Combine(_folder, "window-places.txt"), () => _desk.Now);
        _memory = new(_desk, _mover, () => DisplaySetup.Of(_desk.Monitors), () => _desk.All.Keys.ToArray(), _desk.Later, () => _desk.Busy);
    }

    public void Dispose()
    {
        _memory.Dispose();
        Directory.Delete(_folder, true);
    }

    // ---- The displays: A is the laptop's, B stands to its right at 150 percent, C is portrait to the left ----

    private static readonly SetupDisplay A = new("A", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), 96);
    private static readonly SetupDisplay B = new("B", new(1920, 0, 2560, 1440), new(1920, 0, 2560, 1380), 144);
    private static readonly SetupDisplay C = new("C", new(-1080, 0, 1080, 1920), new(-1080, 0, 1080, 1872), 120);

    private static readonly Int32Rect OnA = new(100, 100, 800, 600), OnB = new(2200, 200, 1200, 900), OnC = new(-1000, 300, 900, 1200),
        Elsewhere = new(300, 250, 640, 480);

    private void Events()
    {
        _memory.Touched();
        _desk.Pass(5000);
    }

    /// <summary>Windows tells of a change of the displays; what Windows does to windows meanwhile is <paramref name="shuffle"/>.</summary>
    private void Change(SetupDisplay[] to, Action? shuffle = null)
    {
        _desk.Monitors = to;
        shuffle?.Invoke();
        _memory.Changed();
        _memory.Touched();
    }

    private void Start(params SetupDisplay[] monitors)
    {
        _desk.Monitors = monitors;
        _memory.Start();
        _desk.Pass(5000);
    }

    // ---- What a setup is ----

    [Fact]
    public void ASetupIsEachDisplaysIdentityPlaceAndScaling()
    {
        var key = DisplaySetup.Of([A, B]).Key;
        Assert.Equal(key, DisplaySetup.Of([B, A]).Key);
        Assert.Equal(key, DisplaySetup.Of([A with { Work = new(0, 40, 1920, 1040) }, B]).Key); // a bar that moves is no other setup
        Assert.NotEqual(key, DisplaySetup.Of([A]).Key);
        Assert.NotEqual(key, DisplaySetup.Of([A, B with { Id = "D" }]).Key);
        Assert.NotEqual(key, DisplaySetup.Of([A, B with { Bounds = new(-2560, 0, 2560, 1440) }]).Key);
        Assert.NotEqual(key, DisplaySetup.Of([A, B with { Bounds = new(1920, 0, 1440, 2560) }]).Key); // turned to portrait
        Assert.NotEqual(key, DisplaySetup.Of([A, B with { Dpi = 96 }]).Key);
    }

    /// <summary>Two equal monitors without a serial number get no identity from DisplayIdentity: their port names them.</summary>
    [Fact]
    public void TwoEqualMonitorsAreToldApartByTheirPort()
    {
        Display[] found =
        [
            new(1, @"\\.\DISPLAY1", new(0, 0, 1920, 1040), true, "port-1"),
            new(2, @"\\.\DISPLAY2", new(1920, 0, 1920, 1040), false, "port-2"),
            new(3, @"\\.\DISPLAY3", new(3840, 0, 1920, 1040), false, "port-3")
        ];
        ConnectedDisplay[] known =
        [
            new(null, "Twin", new(0, 0, 1920, 1080), true, 1),
            new(null, "Twin", new(1920, 0, 1920, 1080), false, 2),
            new("edid-3", "Other", new(3840, 0, 1920, 1080), false, 3)
        ];
        Assert.Equal(["port-1", "port-2", "edid-3"], found.Select(display => DisplaySetup.Identity(display, known)));
    }

    // ---- What is out of place ----

    private static WindowPlace Normal(Int32Rect at) => new(false, at, at);
    private static WindowPlace Maximized(SetupDisplay on, Int32Rect normal) =>
        new(true, new(on.Work.X - 8, on.Work.Y - 8, on.Work.Width + 16, on.Work.Height + 16), normal);

    [Fact]
    public void AWindowInItsPlaceIsNotPutBack()
    {
        var setup = DisplaySetup.Of([A, B]);
        Assert.Null(setup.Target(Normal(OnB), Normal(OnB), minimized: false));
        Assert.Null(setup.Target(Normal(OnB), Normal(OnB with { X = OnB.X + 2 }), false));
        Assert.Equal(OnB, setup.Target(Normal(OnB), Normal(OnA), false)!.Bounds);
        // Maximized on the right display: where it restores to is not worth a touch.
        Assert.Null(setup.Target(Maximized(B, OnB), Maximized(B, OnB with { X = 2000 }), false));
        Assert.NotNull(setup.Target(Maximized(B, OnB), Maximized(A, OnA), false));
        Assert.NotNull(setup.Target(Maximized(B, OnB), Normal(OnB), false));
        Assert.NotNull(setup.Target(Normal(OnB), Maximized(B, OnB), false));
        // Minimized: only where it will come back counts.
        var away = new WindowPlace(false, new(-32000, -32000, 160, 28), OnB);
        Assert.Null(setup.Target(Normal(OnB), away, minimized: true));
        Assert.Equal(OnB, setup.Target(Normal(OnB), away with { Normal = OnA }, true)!.Normal);
    }

    /// <summary>Windows maximizes on the display that holds the restore rectangle.</summary>
    [Fact]
    public void AMaximizedWindowRestoresOnTheDisplayItFilled()
    {
        var target = DisplaySetup.Of([A, B]).Target(Maximized(B, OnA), Normal(OnA), false)!;
        Assert.True(target.Maximized);
        Assert.Equal(1, DisplaySetup.Of([A, B]).DisplayOf(target.Normal));
    }

    // ---- One, two and three displays ----

    [Fact]
    public void OneDisplayAnotherResolutionAndBack()
    {
        var w = _desk.Add(1, new(1000, 500, 800, 500));
        Start(A);
        var small = A with { Bounds = new(0, 0, 1024, 768), Work = new(0, 0, 1024, 728) };
        Change([small], () => w.Bounds = new(200, 200, 800, 500));
        _desk.Pass(5000);
        Change([A]);
        _desk.Pass(5000);
        Assert.Equal(new Int32Rect(1000, 500, 800, 500), w.Bounds);
    }

    [Fact]
    public void TwoDisplaysUnpluggedAndPluggedInAgainWithAMaximizedWindow()
    {
        var normal = _desk.Add(1, OnB);
        var max = _desk.Add(2, OnB);
        var stays = _desk.Add(3, OnA);
        Start(A, B);
        _desk.Maximize(max);
        Events();
        Change([A], () => { normal.Bounds = Elsewhere; _desk.Unplugged(max, OnA); });
        _desk.Pass(5000);
        Change([A, B]);
        _desk.Pass(5000);

        Assert.Equal(OnB, normal.Bounds);
        Assert.True(max.Max);
        Assert.Equal(1, DisplaySetup.Of([A, B]).DisplayOf(max.Bounds));
        Assert.Equal(0, stays.Touches);
        Assert.False(max.OntoMaximized);
    }

    [Fact]
    public void ThreeDisplaysWithPortraitAndMixedScaling()
    {
        var places = new[] { OnA, OnB, OnC };
        var windows = places.Select((at, i) => _desk.Add(i + 1, at)).ToArray();
        var onC = _desk.Add(4, OnC);
        Start(A, B, C);
        _desk.Maximize(onC);
        Events();
        // All land on A, as after undocking.
        Change([A], () => { windows[1].Bounds = Elsewhere; windows[2].Bounds = Elsewhere; _desk.Unplugged(onC, Elsewhere); });
        _desk.Pass(5000);
        Change([A, B, C]);
        _desk.Pass(5000);

        Assert.Equal(places, windows.Select(w => w.Bounds));
        Assert.True(onC.Max);
        Assert.Equal(2, DisplaySetup.Of([A, B, C]).DisplayOf(onC.Bounds));
        Assert.Equal([0, 1, 1], windows.Select(w => w.Touches)); // no flicker: one move each, none for what was in place
    }

    [Fact]
    public void EachSetupHasPlacesOfItsOwn()
    {
        var w = _desk.Add(1, OnB);
        Start(A, B);
        Change([A], () => w.Bounds = OnA);
        _desk.Pass(5000);
        w.Bounds = Elsewhere; // the person arranges the laptop's screen
        Events();
        Change([A, B]);
        _desk.Pass(5000);
        Assert.Equal(OnB, w.Bounds);
        Change([A], () => w.Bounds = OnA);
        _desk.Pass(5000);
        Assert.Equal(Elsewhere, w.Bounds);
    }

    // ---- Settling, flicker, interruption ----

    [Fact]
    public void NothingMovesUntilTheChangeHasSettled()
    {
        var w = _desk.Add(1, OnB);
        Start(A, B);
        Change([A], () => w.Bounds = OnA);
        _desk.Pass(5000);
        Change([A, B]);
        for (var i = 0; i < 5; i++)
        {
            _desk.Pass(1000);
            _memory.Changed(); // more of the same change
        }
        Assert.Equal(0, w.Touches);
        _desk.Pass(5000);
        Assert.Equal(OnB, w.Bounds);
    }

    [Fact]
    public void ADisplayThatIsAwayForASecondLeavesNoTrace()
    {
        var w = _desk.Add(1, OnB);
        var still = _desk.Add(2, OnA);
        Start(A, B);
        Change([A], () => w.Bounds = OnA);
        _desk.Pass(400);
        Change([A, B]); // Windows leaves the window where it pushed it
        _desk.Pass(5000);
        Assert.Equal(OnB, w.Bounds);
        Assert.Equal(1, w.Touches);
        Assert.Equal(0, still.Touches);
    }

    /// <summary>After sleep the displays are the same, and Windows says so late or not in a way that shows: the resume counts as a change.</summary>
    [Fact]
    public void AfterSleepTheSameSetupIsPutBack()
    {
        var w = _desk.Add(1, OnB);
        Start(A, B);
        Change([A, B], () => w.Bounds = OnA);
        _desk.Pass(5000);
        Assert.Equal(OnB, w.Bounds);
    }

    /// <summary>Windows moves windows as soon as the displays have changed, before it has said so.</summary>
    [Fact]
    public void AReadingTakenBeforeTheChangeWasToldDoesNotCount()
    {
        var w = _desk.Add(1, OnB);
        Start(A, B);
        _memory.Touched();
        _desk.Monitors = [A];
        w.Bounds = OnA;
        _desk.Pass(5000); // no word of the change
        Change([A, B]);
        _desk.Pass(5000);
        Assert.Equal(OnB, w.Bounds);
    }

    [Fact]
    public void AReadingIsDroppedWhenTheChangeComesBeforeItCounts()
    {
        var w = _desk.Add(1, OnB);
        Start(A, B);
        w.Bounds = OnA; // Windows has begun to shuffle, the displays still read as before
        _memory.Touched();
        _desk.Pass(1500); // read, not yet counted
        Change([A]);
        _desk.Pass(5000);
        Change([A, B]);
        _desk.Pass(5000);
        Assert.Equal(OnB, w.Bounds);
    }

    [Fact]
    public void ARestoreInterruptedByTheNextChangeLosesNothing()
    {
        var first = _desk.Add(1, OnB);
        var second = _desk.Add(2, OnB with { X = 2400 });
        Start(A, B);
        void Undock() => Change([A], () => { first.Bounds = OnA; second.Bounds = Elsewhere; });
        Undock();
        _desk.Pass(5000);
        Change([A, B]);
        _desk.PassUntil(() => first.Touches + second.Touches == 1);
        Undock(); // the cable comes out again halfway
        _desk.Pass(5000);
        Assert.Equal(1, first.Touches + second.Touches); // nothing more was moved for the setup that left
        Change([A, B]);
        _desk.Pass(5000);
        Assert.Equal(OnB, first.Bounds);
        Assert.Equal(OnB with { X = 2400 }, second.Bounds);
    }

    [Fact]
    public void NothingIsReadOrMovedWhileLockedOrAFullScreenAppRuns()
    {
        var w = _desk.Add(1, OnB);
        Start(A, B);
        _desk.Busy = true;
        Change([A], () => w.Bounds = OnA);
        _desk.Pass(5000);
        Change([A, B]);
        _desk.Pass(60000);
        Assert.Equal(0, w.Touches);
        Assert.Equal(0, _desk.Waiting); // no polling meanwhile
        _desk.Busy = false;
        Events();
        Assert.Equal(OnB, w.Bounds);
    }

    /// <summary>Dragged or sized while the displays settle: the person has decided where it goes.</summary>
    [Fact]
    public void AWindowThePersonMovesMeanwhileStays()
    {
        var w = _desk.Add(1, OnB);
        var other = _desk.Add(2, OnB with { X = 2400 });
        Start(A, B);
        Change([A], () => { w.Bounds = OnA; other.Bounds = Elsewhere; });
        _desk.Pass(5000);
        Change([A, B]);
        _desk.Pass(500);
        w.Bounds = Elsewhere;
        _memory.PersonMoved(1);
        _desk.Pass(5000);
        Assert.Equal(Elsewhere, w.Bounds);
        Assert.Equal(OnB with { X = 2400 }, other.Bounds);
        // From then on that is its place.
        Change([A]);
        _desk.Pass(5000);
        w.Bounds = OnA;
        Change([A, B]);
        _desk.Pass(5000);
        Assert.Equal(Elsewhere, w.Bounds);
    }

    /// <summary>A window command or a workspace in those seconds is the person's wish as much as a drag.</summary>
    [Fact]
    public void AWindowMovedForThePersonMeanwhileStays()
    {
        var w = _desk.Add(1, OnB);
        var max = _desk.Add(2, OnB with { X = 2400 });
        Start(A, B);
        Change([A], () => { w.Bounds = OnA; max.Bounds = Elsewhere; });
        _desk.Pass(5000);
        Change([A, B]);
        _desk.Pass(500);
        w.Bounds = Elsewhere;
        _mover.Move(1, Elsewhere, MoveSource.User); // already there: still what was asked for
        _mover.MovedByPerson(2); // what moves without the mover says so itself
        _desk.Pass(5000);
        Assert.Equal(Elsewhere, w.Bounds);
        Assert.Equal(Elsewhere, max.Bounds);
    }

    [Fact]
    public void ATiledWindowKeepsItsTileAcrossTheDisplayRestore()
    {
        var tiled = _desk.Add(1, OnB);
        var ordinary = _desk.Add(2, OnB with { X = 2400 });
        Start(A, B);
        Change([A], () => { tiled.Bounds = OnA; ordinary.Bounds = Elsewhere; });
        _desk.Pass(5000);
        var tile = new Int32Rect(0, 0, 960, 1040);
        _mover.Hold(1, MoveSource.Tiling);
        tiled.Bounds = tile; // Tiling claimed the window before DisplayMemory settled.
        Change([A, B]);
        _desk.Pass(5000);
        Assert.Equal(tile, tiled.Bounds);
        Assert.Equal(OnB with { X = 2400 }, ordinary.Bounds);
    }

    /// <summary>Tiling lays no maximized window out: after a display change the memory takes it back, also with a tiling journal.</summary>
    [Fact]
    public void AMaximizedTiledWindowGoesBackToItsDisplay()
    {
        var tiled = _desk.Add(1, OnB);
        _mover.Owe(1, Normal(OnA), MoveSource.Tiling);
        _mover.Hold(1, MoveSource.Tiling);
        Start(A, B);
        _desk.Maximize(tiled);
        Events();
        Change([A], () => _desk.Unplugged(tiled, OnA));
        _desk.Pass(5000);
        Change([A, B]);
        _desk.Pass(5000);
        Assert.True(tiled.Max);
        Assert.Equal(OnB, tiled.Normal);
    }

    /// <summary>A window still owed its place, dropped somewhere before it could be put back.</summary>
    [Fact]
    public void AnOwedWindowThePersonMovesStays()
    {
        var w = _desk.Add(1, OnB);
        Start(A, B);
        Change([A], () => w.Bounds = OnA);
        _desk.Pass(5000);
        w.Traits = WindowTraits.Cloaked;
        Change([A, B]);
        _desk.Pass(5000);
        w.Traits = WindowTraits.None;
        w.Bounds = Elsewhere;
        _memory.PersonMoved(1);
        Events();
        Assert.Equal(Elsewhere, w.Bounds);
        Assert.Equal(0, w.Touches);
    }

    /// <summary>Release review finding 3: ten slow windows must not be asked one after another in one callback.</summary>
    [Fact]
    public void SlowWindowsDoNotShareOneCallback()
    {
        var windows = Enumerable.Range(1, 10).Select(i => _desk.Add(i, OnB)).ToArray();
        Start(A, B);
        Change([A], () => { foreach (var w in windows) w.Bounds = OnA; });
        _desk.Pass(10000);
        foreach (var w in windows) w.AnswersAfter = 1000;
        _desk.Longest = 0;
        Change([A, B]);
        _desk.Pass(10000);
        Assert.InRange(_desk.Longest, 0, 200);
        _desk.Longest = 0;
        Events(); // the ones still owed their place are asked again
        Assert.InRange(_desk.Longest, 1, 200);
        Assert.All(windows, w => Assert.Equal(0, w.Touches));

        foreach (var w in windows) w.AnswersAfter = 0;
        Events();
        Assert.All(windows, w => Assert.Equal(OnB, w.Bounds));
    }

    [Fact]
    public void AWindowThatNeedsNoMoveIsNotAskedWhetherItAnswers()
    {
        var w = _desk.Add(1, OnB);
        Start(A, B);
        w.AnswersAfter = 1000;
        _desk.Longest = 0;
        Change([A, B]);
        _desk.Pass(10000);
        Assert.Equal(0, _desk.Longest);
    }

    [Fact]
    public void ClosedWindowsAreDroppedFromEverySetup()
    {
        _desk.Add(1, OnB);
        _desk.Add(2, OnA);
        Start(A, B);
        Change([A]);
        _desk.Pass(10000);
        Assert.Equal((2, 4), _memory.Kept);
        _desk.All.Remove(1); // closed while the dock did not list it, so nothing said so
        Change([A, B]);
        _desk.Pass(10000);
        Assert.Equal((2, 2), _memory.Kept);
    }

    /// <summary>Every resolution and remote session is a setup of its own: only the last ones are kept.</summary>
    [Fact]
    public void OnlyTheSetupsUsedLastAreKept()
    {
        var w = _desk.Add(1, OnB);
        Start(A, B);
        void To(SetupDisplay[] monitors, Int32Rect at)
        {
            Change(monitors, () => w.Bounds = at);
            _desk.Pass(10000);
        }
        SetupDisplay[] Session(int i) => [A with { Bounds = new(0, 0, 1000 + i, 1080) }];
        To([A], OnA);
        for (var i = 0; i < 14; i++) To(Session(i), OnA); // 16 setups with A+B and A
        To([A, B], Elsewhere);
        Assert.Equal(OnB, w.Bounds); // all still there, and A+B is now the one used last
        To(Session(14), OnA); // one too many: A, used longest ago, goes
        Assert.Equal(16, _memory.Kept.Setups);
        To([A, B], Elsewhere);
        Assert.Equal(OnB, w.Bounds);
    }

    /// <summary>Every monitor off: nothing is moved until one is back.</summary>
    [Fact]
    public void WithNoDisplayNothingMoves()
    {
        var w = _desk.Add(1, OnB);
        Start(A, B);
        Change([]);
        _desk.Pass(60000);
        Assert.Equal(0, w.Touches);
        Assert.Equal(0, _desk.Waiting);
        Change([A, B], () => w.Bounds = OnA);
        _desk.Pass(5000);
        Assert.Equal(OnB, w.Bounds);
    }

    // ---- What is left alone ----

    [Fact]
    public void ANewSetupMovesOnlyWhatNoDisplayShows()
    {
        var lost = _desk.Add(1, OnB);
        var seen = _desk.Add(2, OnA);
        Start(A, B);
        Change([A]); // Windows did nothing
        _desk.Pass(5000);
        Assert.Equal(0, seen.Touches);
        Assert.Equal(WindowPlacement.Fit(OnB, A.Work, center: true), lost.Bounds);
    }

    [Theory]
    [InlineData(nameof(WindowTraits.Dragged))]
    [InlineData(nameof(WindowTraits.Elevated))]
    [InlineData(nameof(WindowTraits.FullScreen))]
    [InlineData(nameof(WindowTraits.Parked))]
    public void SomeWindowsAreNotMoved(string trait)
    {
        var w = _desk.Add(1, OnB);
        Start(A, B);
        Change([A], () => w.Bounds = OnA);
        _desk.Pass(5000);
        w.Traits = Enum.Parse<WindowTraits>(trait);
        Change([A, B]);
        _desk.Pass(5000);
        Assert.Equal(0, w.Touches);
    }

    /// <summary>A window on another virtual desktop, or one of a program that does not answer, goes back when it can.</summary>
    [Theory]
    [InlineData(nameof(WindowTraits.Cloaked))]
    [InlineData(nameof(WindowTraits.Hung))]
    [InlineData(nameof(WindowTraits.Hidden))] // closed to the tray: the same window when it is opened again
    public void AWindowThatCannotBeMovedNowGoesBackLater(string trait)
    {
        var w = _desk.Add(1, OnB);
        Start(A, B);
        Change([A], () => w.Bounds = OnA);
        _desk.Pass(5000);
        w.Traits = Enum.Parse<WindowTraits>(trait);
        Change([A, B]);
        _desk.Pass(5000);
        Assert.Equal(0, w.Touches);
        Events(); // still away: where it is now is not remembered
        w.Traits = WindowTraits.None;
        Events();
        Assert.Equal(OnB, w.Bounds);
    }

    [Fact]
    public void AWindowPutAsideByAHigherFeatureIsNeitherReadNorMoved()
    {
        var w = _desk.Add(1, OnB);
        Start(A, B);
        _mover.Hold(1, MoveSource.Reveal);
        w.Bounds = new(4470, 200, 1200, 900); // slid to the edge
        Events();
        Change([A], () => w.Bounds = OnA);
        _desk.Pass(5000);
        Change([A, B]);
        _desk.Pass(5000);
        Assert.Equal(0, w.Touches);
        _mover.Release(1, MoveSource.Reveal);
        Change([A, B]);
        _desk.Pass(5000);
        Assert.Equal(OnB, w.Bounds);
    }

    [Fact]
    public void AMinimizedWindowStaysMinimizedAndComesBackInItsPlace()
    {
        var w = _desk.Add(1, OnB);
        Start(A, B);
        Change([A], () => { w.Min = true; w.Normal = OnA; });
        _desk.Pass(5000);
        Change([A, B]);
        _desk.Pass(5000);
        Assert.True(w.Min);
        Assert.Equal(OnB, w.Normal);
    }

    [Fact]
    public void AClosedWindowsHandleGivenOutAgainIsAnotherWindow()
    {
        var w = _desk.Add(1, OnB);
        Start(A, B);
        Change([A]);
        _desk.Pass(5000);
        _desk.All.Remove(1);
        _memory.Forget(1);
        var other = _desk.Add(1, OnA);
        other.Started = 2;
        Change([A, B]);
        _desk.Pass(5000);
        Assert.Equal(0, other.Touches);
        Assert.Equal(1, w.Touches); // brought onto A when B left, then gone
    }

    [Fact]
    public void TheWindowInFrontStaysInFront()
    {
        var max = _desk.Add(1, OnB);
        _desk.Add(2, OnA);
        Start(A, B);
        _desk.Maximize(max);
        Events();
        Change([A], () => _desk.Unplugged(max, Elsewhere));
        _desk.Pass(5000);
        _desk.Front = 2;
        Change([A, B]);
        _desk.Pass(5000);
        Assert.True(max.Max);
        Assert.Equal(2, _desk.Front);
    }

    /// <summary>The person sees what was put back as the right place: neither exit nor a crash undoes it.</summary>
    [Fact]
    public void WhatWasPutBackIsNotUndoneOnExit()
    {
        var w = _desk.Add(1, OnB);
        Start(A, B);
        Change([A], () => w.Bounds = OnA);
        _desk.Pass(5000);
        Change([A, B]);
        _desk.Pass(5000);
        Assert.False(File.Exists(Path.Combine(_folder, "window-places.txt")));
        _mover.PutBackAll();
        Assert.Equal(OnB, w.Bounds);
    }

    [Fact]
    public void SwitchedOffNothingIsLeftWaiting()
    {
        _desk.Add(1, OnA);
        Start(A);
        Change([A, B]);
        _memory.Dispose();
        Assert.Equal(0, _desk.Waiting);
    }

    // ---- The setting ----

    [Fact]
    public void ItIsOffUntilSwitchedOnAlsoForAnOldFile()
    {
        Assert.False(new DisplayRestoreSettings().Enabled);
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, "{}");
        Assert.NotEqual(true, new DockSettingsStore(path).Load().Settings.DisplayRestore?.Enabled);
    }

    /// <summary>Windows as the mover sees them, on the monitors of a test: a maximized window does not leave its display, and is
    /// maximized on the display that holds its restore rectangle.</summary>
    private sealed class Desk : IWindowSystem
    {
        internal sealed class Window
        {
            internal long Started = 1;
            internal WindowTraits Traits;
            internal Int32Rect Bounds, Normal;
            internal bool Max, Min, OntoMaximized;
            internal int Touches;
            /// <summary>How long the program takes to answer what is sent to it.</summary>
            internal int AnswersAfter;
        }

        internal readonly Dictionary<nint, Window> All = [];
        internal SetupDisplay[] Monitors = [];
        internal nint Front;
        internal long Now;
        internal bool Busy;
        private readonly List<Pending> _timers = [];

        internal Window Add(nint handle, Int32Rect at) => All[handle] = new() { Bounds = at, Normal = at };

        private Int32Rect Filling(Int32Rect normal)
        {
            var setup = DisplaySetup.Of(Monitors);
            var work = Monitors[Math.Max(0, setup.DisplayOf(normal))].Work;
            return new(work.X - 8, work.Y - 8, work.Width + 16, work.Height + 16);
        }

        internal void Maximize(Window w) { w.Max = true; w.Bounds = Filling(w.Normal); }

        /// <summary>As Windows does with a maximized window whose display is gone: maximized on one that is left.</summary>
        internal void Unplugged(Window w, Int32Rect normal) { w.Normal = normal; w.Bounds = Filling(normal); }

        public WindowId? Identify(nint window) => All.TryGetValue(window, out var w) ? new(window, w.Started) : null;

        /// <summary>As the real call: it waits for the answer, and a program that gives none in time counts as hung.</summary>
        public WindowTraits Traits(nint window, int ping)
        {
            var w = All[window];
            var traits = w.Traits | (w.Max && !w.Min ? WindowTraits.Maximized : 0) | (w.Min ? WindowTraits.Minimized : 0);
            if (ping == 0) return traits;
            Now += Math.Min(ping, w.AnswersAfter);
            return w.AnswersAfter > ping ? traits | WindowTraits.Hung : traits;
        }

        public WindowTraits Traits(nint window) => Traits(window, 200);

        public (Int32Rect Bounds, Int32Rect Frame)? Rects(nint window) => (All[window].Bounds, All[window].Bounds);

        public WindowPlace? Place(nint window)
        {
            var w = All[window];
            return new(w.Max, w.Min ? new(-32000, -32000, 160, 28) : w.Bounds, w.Normal);
        }

        public void Unmaximize(nint window)
        {
            var w = All[window];
            w.Max = false;
            w.Bounds = w.Normal;
        }

        public bool PutBack(nint window, WindowPlace place)
        {
            var w = All[window];
            w.Touches++;
            if (w.Min) (w.Normal, w.Max) = (place.Normal, place.Maximized);
            else if (place.Maximized)
            {
                w.OntoMaximized |= w.Max;
                if (w.Max) return true; // stays on its display
                w.Normal = place.Normal;
                Maximize(w);
                Front = window;
            }
            else
            {
                if (w.Max) w.Normal = place.Normal;
                w.Max = false;
                w.Bounds = place.Bounds;
                if (!w.Normal.IsEmpty && Math.Abs(w.Normal.Width - place.Bounds.Width) <= 2) w.Normal = place.Bounds;
            }
            return true;
        }

        public bool SetBounds(nint window, Int32Rect bounds) => throw new NotSupportedException("A restore puts a place back.");
        public Display[] Screens() => Monitors.Select((m, i) => new Display(i + 1, m.Id, m.Work, i == 0)).ToArray();
        public nint Foreground() => Front;
        public void Activate(nint window) => Front = window;

        // ---- The clock ----

        private sealed class Pending : IDisposable
        {
            internal long Due;
            internal Action Then = null!;
            internal List<Pending> Owner = null!;
            public void Dispose() => Owner.Remove(this);
        }

        internal int Waiting => _timers.Count;
        /// <summary>The longest one callback has held the interface thread.</summary>
        internal long Longest;

        internal IDisposable Later(TimeSpan time, Action then)
        {
            var pending = new Pending { Due = Now + (long)time.TotalMilliseconds, Then = then, Owner = _timers };
            _timers.Add(pending);
            return pending;
        }

        private bool Next(long until)
        {
            var next = _timers.Where(t => t.Due <= until).OrderBy(t => t.Due).FirstOrDefault();
            if (next is null) return false;
            _timers.Remove(next);
            Now = Math.Max(Now, next.Due);
            var before = Now;
            next.Then();
            Longest = Math.Max(Longest, Now - before);
            return true;
        }

        internal void Pass(long milliseconds)
        {
            var until = Now + milliseconds;
            while (Next(until)) { }
            Now = until;
        }

        internal void PassUntil(Func<bool> done)
        {
            while (!done()) Assert.True(Next(long.MaxValue), "Nothing more is waiting.");
        }
    }
}
