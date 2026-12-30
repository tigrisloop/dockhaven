using System.IO;
using System.Windows;
using Dockhaven.Services;
using Dockhaven.Services.Tiling;
using Xunit;

namespace Dockhaven.Tests;

public sealed class TilingHostTests : IDisposable
{
    private static readonly Int32Rect Original = new(50, 70, 600, 400);
    private static readonly Display A = new(100, "A", new(0, 0, 1000, 700), true);
    private static readonly Display B = new(200, "B", new(1000, 0, 600, 1000), false);
    private readonly Desk _desk = new();
    private readonly WindowMover _mover;
    private readonly TilingHost _host;
    private readonly string _journal;

    public TilingHostTests()
    {
        var data = Environment.GetEnvironmentVariable("DOCKHAVEN_DATA") ?? Path.GetTempPath();
        _journal = Path.Combine(data, "f23-" + Guid.NewGuid().ToString("N") + ".txt");
        _desk.Windows.Displays = [A, B];
        _desk.Windows.All.Clear();
        _mover = new(_desk.Windows, _journal, () => _desk.Windows.Now);
        _host = new(_desk, _desk.Windows, _mover, _desk.Events, _desk.After, window => _desk.FloatRules.Contains(window));
    }

    public void Dispose()
    {
        _host.Dispose();
        File.Delete(_journal);
        File.Delete(_journal + ".tmp");
    }

    private void Enable(params Display[] displays)
    {
        _host.Configure(displays.ToDictionary(display => display.Key, _ => new TilingChoice(TilingLayout.Columns, 0)));
        _desk.Run();
    }

    [Fact]
    public void OffUsesNoSubscriptionsOrScheduleAndRestores()
    {
        _desk.Add(1);
        Enable();
        Assert.Empty(_desk.Hooks);
        Assert.Equal(0, _desk.Watches);
        Assert.Empty(_desk.Timers);
        Assert.False(File.Exists(_journal));
        Enable(A);
        Assert.Equal(A.Work, _desk.Windows[1].Bounds);
        Assert.True(_mover.Has(1, MoveSource.Tiling));
        Enable();
        Assert.Equal(Original, _desk.Windows[1].Bounds);
        Assert.Empty(_desk.Hooks);
        Assert.Equal(0, _desk.Watches);
        Assert.Empty(_desk.Timers);
        Assert.False(File.Exists(_journal));
    }

    [Theory]
    [InlineData((int)WindowTraits.Hidden)]
    [InlineData((int)WindowTraits.Cloaked)]
    [InlineData((int)WindowTraits.Minimized)]
    [InlineData((int)WindowTraits.Maximized)]
    [InlineData((int)WindowTraits.FullScreen)]
    [InlineData((int)WindowTraits.Elevated)]
    [InlineData((int)WindowTraits.Hung)]
    [InlineData((int)WindowTraits.Parked)]
    [InlineData((int)WindowTraits.Own)]
    public void IneligibleWindowsAreUntouched(int traits)
    {
        _desk.Add(1).Traits = (WindowTraits)traits;
        _desk.Add(2);
        Enable(A);
        Assert.Equal(0, _desk.Windows[1].Moves);
        Assert.False(_mover.Has(1, MoveSource.Tiling));
        Assert.Equal(A.Work, _desk.Windows[2].Bounds);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void FixedSizeAndNonAppWindowsAreUntouched(bool fixedSize, bool app)
    {
        _desk.Add(1).FixedSize = fixedSize;
        _desk.Add(2);
        if (!app) _desk.Excluded.Add(1);
        Enable(A);
        Assert.Equal(0, _desk.Windows[1].Moves);
        Assert.Equal(A.Work, _desk.Windows[2].Bounds);
    }

    [Fact]
    public void OneLayoutPerDisplayAndDesktopFromCloakEvents()
    {
        _desk.Add(1);
        _desk.Add(2);
        _desk.Add(3, B.Handle);
        _desk.Add(4, desktop: "second").Traits = WindowTraits.Cloaked;
        _host.Configure(new Dictionary<string, TilingChoice>
        {
            [A.Key] = new(TilingLayout.Columns, 0),
            [B.Key] = new(TilingLayout.Rows, 10)
        });
        _desk.Run();
        Assert.Equal(500, _desk.Windows[1].Bounds.Width);
        Assert.Equal(new Int32Rect(1015, 15, 570, 970), _desk.Windows[3].Bounds);
        Assert.Equal(0, _desk.Windows[4].Moves);
        _desk.Windows[1].Traits = _desk.Windows[2].Traits = _desk.Windows[3].Traits = WindowTraits.Cloaked;
        _desk.Windows[4].Traits = WindowTraits.None;
        _desk.Send(0x8017, 2);
        _desk.Send(0x8018, 4);
        _desk.Run();
        Assert.Equal(A.Work, _desk.Windows[4].Bounds);
        Assert.Equal(500, _desk.Windows[1].Bounds.Width);
        Assert.All(_desk.Windows.All.Values, window => Assert.Equal(1, window.Moves));
        _desk.Windows[1].Traits = _desk.Windows[2].Traits = WindowTraits.None;
        _desk.Windows[4].Traits = WindowTraits.Cloaked;
        _desk.Send(0x8017, 4);
        _desk.Send(0x8018, 1);
        _desk.Run();
        Assert.Equal(new Int32Rect(500, 0, 500, 700), _desk.Windows[2].Bounds);
    }

    [Fact]
    public void NewClosedMinimizedRestoredAndMaximizedWindowsChangeTheTiles()
    {
        _desk.Add(1);
        Enable(A);
        _desk.Add(2);
        _desk.Send(WindowEvents.Show, 2);
        _desk.Run();
        Assert.Equal(500, _desk.Windows[2].Bounds.Width);
        foreach (var (trait, away, back) in new[]
        {
            (WindowTraits.Minimized, WindowEvents.MinimizeStart, WindowEvents.MinimizeEnd),
            (WindowTraits.Maximized, WindowEvents.LocationChange, WindowEvents.LocationChange)
        })
        {
            var moves = _desk.Windows[2].Moves;
            _desk.Windows[2].Traits = trait;
            _desk.Send(away, 2);
            _desk.Run();
            Assert.Equal(A.Work, _desk.Windows[1].Bounds);
            Assert.Equal(moves, _desk.Windows[2].Moves);
            _desk.Windows[2].Traits = WindowTraits.None;
            _desk.Send(back, 2);
            _desk.Run();
            Assert.Equal(500, _desk.Windows[1].Bounds.Width);
        }
        _desk.Windows.All.Remove(2);
        _desk.Send(WindowEvents.Destroy, 2);
        _desk.Run();
        Assert.Equal(A.Work, _desk.Windows[1].Bounds);
        Assert.False(_mover.Has(2, MoveSource.Tiling));
    }

    [Fact]
    public void ADragSuspendsAllMovesAndTheDroppedWindowFloats()
    {
        _desk.Add(1);
        Enable(A);
        _desk.Send(0x000A, 1);
        _desk.Add(2);
        _desk.Send(WindowEvents.Show, 2);
        _desk.Run();
        Assert.Equal(0, _desk.Windows[2].Moves);
        var dropped = Original with { X = 120 };
        _desk.Windows[1].Bounds = dropped;
        _desk.Send(WindowEvents.MoveSizeEnd, 1);
        _desk.Run();
        Assert.Equal(dropped, _desk.Windows[1].Bounds);
        Assert.Equal(A.Work, _desk.Windows[2].Bounds);
        Assert.False(_mover.Has(1, MoveSource.Tiling));
        Enable();
        Assert.Equal(dropped, _desk.Windows[1].Bounds);
    }

    [Fact]
    public void AnExternalUserMoveWinsEvenWhenItIsAlreadyInTheRightPlace()
    {
        _desk.Add(1);
        _desk.Add(2);
        Enable(A);
        var left = _desk.Windows[1].Bounds;
        Assert.Equal(MoveResult.Moved, _mover.Move(1, left, MoveSource.User));
        _desk.Run();
        Assert.Equal(left, _desk.Windows[1].Bounds);
        Assert.Equal(A.Work, _desk.Windows[2].Bounds);
        Assert.False(_mover.Has(1, MoveSource.Tiling));
        Assert.True(_host.Retile(1));
        _desk.Run();
        Assert.Equal(500, _desk.Windows[2].Bounds.Width);
    }

    [Fact]
    public void PauseRestoresAndResumeTilesAndSavesAgain()
    {
        _desk.Add(1);
        Enable(A);
        _host.SetPaused(true);
        _desk.Run();
        Assert.Equal(Original, _desk.Windows[1].Bounds);
        _desk.Add(2);
        _desk.Send(WindowEvents.Show, 2);
        _desk.Run();
        Assert.Equal(0, _desk.Windows[2].Moves);
        _host.SetPaused(false);
        _desk.Run();
        Assert.Equal(500, _desk.Windows[2].Bounds.Width);
        new WindowMover(_desk.Windows, _journal).RecoverAfterCrash();
        Assert.Equal(Original, _desk.Windows[1].Bounds);
        Assert.Equal(Original, _desk.Windows[2].Bounds);
    }

    [Fact]
    public void SleepAndLockPauseWorkUntilEventsSayItIsSafe()
    {
        _desk.Add(1);
        _desk.Busy = true;
        Enable(A);
        Assert.Equal(0, _desk.Windows[1].Moves);
        _desk.Busy = false;
        _desk.StateChanged();
        _desk.Run();
        Assert.Equal(A.Work, _desk.Windows[1].Bounds);
        _desk.SleepChanged(true);
        _desk.Add(2);
        _desk.Send(WindowEvents.Show, 2);
        _desk.Run();
        Assert.Equal(0, _desk.Windows[2].Moves);
        _desk.SleepChanged(false);
        _desk.Run();
        Assert.Equal(500, _desk.Windows[2].Bounds.Width);
    }

    [Fact]
    public void TilingWinsDisplayRestoreAndLeavesADisabledDestinationUntiled()
    {
        _desk.Add(1);
        Enable(A);
        var target = new WindowPlace(false, Original, Original);
        Assert.Equal(MoveResult.Outranked, _mover.PlaceAgain(1, target, MoveSource.DisplayRestore));
        _desk.Windows.Displays = [B];
        _desk.Monitors[1] = B.Handle;
        _desk.Windows[1].Bounds = B.Work;
        _desk.TopologyChanged();
        _desk.Run();
        Assert.InRange(_desk.Windows[1].Bounds.X, B.Work.X, B.Work.X + B.Work.Width - 1);
        Assert.Equal(Original.Width, _desk.Windows[1].Bounds.Width);
        Assert.False(_mover.Has(1, MoveSource.Tiling));
    }

    [Fact]
    public void ARefusingWindowFloatsAndItsEventsCannotRestartTheLoop()
    {
        _desk.Add(1).Takes = asked => asked with { Width = 730 };
        _desk.Add(2);
        Enable(A);
        Assert.InRange(_desk.Windows[1].Moves, 2, 9);
        Assert.Equal(A.Work, _desk.Windows[2].Bounds);
        var moves = _desk.Windows[1].Moves;
        for (int i = 0; i < 12; i++) _desk.Send(WindowEvents.LocationChange, 1);
        _desk.Run();
        Assert.Equal(moves, _desk.Windows[1].Moves);
        Enable();
        Assert.Equal(Original, _desk.Windows[1].Bounds);
    }

    [Fact]
    public void OverflowWaitsWithoutASliverAndReturnsWhenSpaceOpens()
    {
        for (int window = 1; window <= 6; window++) _desk.Add(window);
        Enable(A);
        Assert.Equal(0, _desk.Windows[6].Moves);
        Assert.All(_desk.Windows.All.Values.Take(5), window => Assert.True(window.Bounds.Width >= 200));
        _desk.Windows.All.Remove(2);
        _desk.Send(WindowEvents.Destroy, 2);
        _desk.Run();
        Assert.Equal(200, _desk.Windows[6].Bounds.Width);
    }

    [Theory]
    [InlineData(0x00C40000, 0, false, "App", true)]
    [InlineData(0x00C00000, 0, false, "App", false)]
    [InlineData(0x40C40000, 0, false, "App", false)]
    [InlineData(0x00C40000, 0, true, "App", false)]
    [InlineData(0x00C40000, 0x80, false, "App", false)]
    [InlineData(0x00C40000, 0x1, false, "App", false)]
    [InlineData(0x00C40000, 0x08000000, false, "App", false)]
    [InlineData(0x00C40000, 0, false, "#32770", false)]
    public void NativeWindowStylesMustIdentifyAnUnownedResizableApp(int style, int extended, bool owned, string name, bool expected) =>
        Assert.Equal(expected, TilingDesktop.IsAppWindow(style, extended, owned, name));

    [Fact]
    public void ARejectedHookLeavesNothingRunning()
    {
        _desk.Add(1);
        _desk.RejectHook = WindowEvents.Cloaked;
        Enable(A);
        Assert.Empty(_desk.Hooks);
        Assert.Equal(0, _desk.Watches);
        Assert.Empty(_desk.Timers);
        Assert.Equal(0, _desk.Windows[1].Moves);
    }

    [Fact]
    public void AReusedHandleGetsItsOwnOriginalPlaceAndLosesOldFloat()
    {
        _desk.Add(1);
        Enable(A);
        Assert.True(_host.Float(1));
        _desk.Run();
        var replacement = _desk.Add(1);
        replacement.Started = 2;
        var secondPlace = Original with { X = 250 };
        replacement.Bounds = secondPlace;
        _desk.Send(WindowEvents.Destroy, 1);
        _desk.Send(WindowEvents.Show, 1);
        _desk.Run();
        Assert.Equal(A.Work, replacement.Bounds);
        Enable();
        Assert.Equal(secondPlace, replacement.Bounds);
    }

    [Fact]
    public void DisableRestoresThePlaceItFoundAfterAStartingRule()
    {
        _desk.Add(1);
        var startingPlace = Original with { X = 111 };
        Assert.Equal(MoveResult.Moved, _mover.Move(1, startingPlace, MoveSource.StartPosition));
        Enable(A);
        Enable();
        Assert.Equal(startingPlace, _desk.Windows[1].Bounds);
        Assert.True(_mover.Has(1, MoveSource.StartPosition));
        _mover.PutBack(MoveSource.StartPosition);
        Assert.Equal(Original, _desk.Windows[1].Bounds);
    }

    [Fact]
    public void AWindowThatMovesItselfToAnotherDisplayCannotRestartItsAttempts()
    {
        _desk.Add(1).Takes = asked =>
        {
            _desk.Monitors[1] = asked.X < B.Work.X ? B.Handle : A.Handle;
            return asked with { Width = 440 };
        };
        Enable(A, B);
        var moves = _desk.Windows[1].Moves;
        Assert.InRange(moves, 1, 9);
        _desk.Send(WindowEvents.LocationChange, 1);
        _desk.Run();
        Assert.Equal(moves, _desk.Windows[1].Moves);
    }

    [Fact]
    public void ANewOrChangedFloatRuleRestoresTheWindowAndKeepsItUntiled()
    {
        _desk.Add(1);
        _desk.Add(2);
        _desk.FloatRules.Add(2);
        Enable(A);
        Assert.Equal(0, _desk.Windows[2].Moves);
        _desk.FloatRules.Add(1);
        _host.RulesChanged();
        _desk.Run();
        Assert.Equal(Original, _desk.Windows[1].Bounds);
        _desk.FloatRules.Remove(2);
        _host.RulesChanged();
        _desk.Run();
        Assert.Equal(A.Work, _desk.Windows[2].Bounds);
    }

    [Fact]
    public void DirectionalActionsAndMonocleOrderUseTheCurrentLayout()
    {
        _desk.Add(1);
        _desk.Add(2);
        _desk.Add(3);
        Enable(A);
        Assert.True(_host.Focus(1, TilingDirection.Right));
        Assert.Equal(2, _desk.Windows.Front);
        Assert.True(_host.Resize(1, TilingDirection.Right, 0.1));
        _desk.Run();
        Assert.True(_desk.Windows[1].Bounds.Width > 334);
        Assert.True(_host.Swap(1, TilingDirection.Right));
        _desk.Run();
        Assert.Equal(0, _desk.Windows[2].Bounds.X);
        Assert.True(_host.ChooseLayout(A.Key, TilingLayout.Monocle));
        _desk.Run();
        Assert.True(_host.Focus(2, TilingDirection.Right));
        Assert.Equal(1, _desk.Windows.Front);
        Assert.True(_host.Focus(2, TilingDirection.Left));
        Assert.Equal(3, _desk.Windows.Front);
        Assert.True(_host.Swap(2, TilingDirection.Right));
        _desk.Run();
        Assert.True(_host.Focus(2, TilingDirection.Right));
        Assert.Equal(3, _desk.Windows.Front);
        Assert.False(_host.Resize(2, TilingDirection.Right, 0.1));
    }

    [Fact]
    public void SessionEndLeavesTheJournalAndTheSharedExitPathRestoresOtherwise()
    {
        _desk.Add(1);
        Enable(A);
        _host.Shutdown(sessionEnds: true);
        _mover.PutBackAtExit(sessionEnds: true);
        Assert.Equal(A.Work, _desk.Windows[1].Bounds);
        Assert.Empty(_desk.Hooks);
        Assert.True(File.Exists(_journal));
        _mover.PutBackAtExit(sessionEnds: false);
        Assert.Equal(Original, _desk.Windows[1].Bounds);
        Assert.False(File.Exists(_journal));
    }

    [Fact]
    public void TurningOffDuringADragDefersRestoreWithoutATilingListener()
    {
        _desk.Add(1);
        Enable(A);
        _desk.Dragged = 1;
        _desk.Send(WindowEvents.MoveSizeStart, 1);
        Enable();
        Assert.Equal(A.Work, _desk.Windows[1].Bounds);
        Assert.Empty(_desk.Hooks);
        Assert.Equal(0, _desk.Watches);
        Assert.Empty(_desk.Timers);
        _desk.Dragged = 0;
        _mover.RestoreStoppedTiling(() => false);
        Assert.Equal(Original, _desk.Windows[1].Bounds);
        Assert.False(File.Exists(_journal));
    }

    [Fact]
    public void AnInitiallyMaximizedBackgroundWindowJoinsWhenRestored()
    {
        var window = _desk.Add(1);
        window.Traits = WindowTraits.Maximized;
        _desk.Add(2);
        _desk.Windows.Front = 2;
        Enable(A);
        Assert.Equal(0, window.Moves);
        window.Traits = WindowTraits.None;
        _desk.Send(WindowEvents.LocationChange, 1);
        _desk.Run();
        Assert.Equal(500, window.Bounds.Width);
    }

    [Fact]
    public void DestroyEventClearsAnOldHandleEvenWhenTheSameProcessReusesIt()
    {
        _desk.Add(1);
        Enable(A);
        Assert.True(_host.Float(1));
        _desk.Run();
        var original = Original with { X = 220 };
        _desk.Windows.All.Remove(1);
        _desk.Send(WindowEvents.Destroy, 1);
        var replacement = _desk.Add(1);
        replacement.Bounds = original;
        _desk.Send(WindowEvents.Show, 1);
        _desk.Run();
        Assert.Equal(A.Work, replacement.Bounds);
        Enable();
        Assert.Equal(original, replacement.Bounds);
    }

    [Fact]
    public void EachMoveYieldsSoADragCanInterruptTheRestOfTheBatch()
    {
        _desk.Add(1);
        _desk.Add(2);
        _host.Configure(new Dictionary<string, TilingChoice> { [A.Key] = new(TilingLayout.Columns, 0) });
        _desk.Step();
        Assert.Equal(1, _desk.Windows.All.Values.Sum(window => window.Moves));
        _desk.Send(WindowEvents.MoveSizeStart, 99);
        _desk.Run();
        Assert.Equal(1, _desk.Windows.All.Values.Sum(window => window.Moves));
        _desk.Send(WindowEvents.MoveSizeEnd, 99);
        _desk.Run();
        Assert.Equal(2, _desk.Windows.All.Values.Sum(window => window.Moves));
    }

    [Fact]
    public void CommandsActOnTheWindowInFront()
    {
        _desk.Add(1);
        _desk.Add(2);
        Enable(A);
        Assert.True(Run("focusRight", 1));
        Assert.Equal(2, _desk.Windows.Front);
        Assert.False(Run("focusRight", 2));
        Assert.True(Run("swapRight", 1));
        Assert.Equal(500, _desk.Windows[1].Bounds.X);
        // The arrow moves the edge the window shares: the right window grows leftwards, then gives that space back.
        Assert.True(Run("resizeLeft", 1));
        Assert.Equal(new Int32Rect(450, 0, 550, 700), _desk.Windows[1].Bounds);
        Assert.True(Run("resizeRight", 1));
        Assert.Equal(new Int32Rect(500, 0, 500, 700), _desk.Windows[1].Bounds);
        Assert.False(Run("resizeUp", 1));
        Assert.True(Run("float", 1));
        Assert.Equal(A.Work, _desk.Windows[2].Bounds);
        Assert.True(Run("retile", 1));
        Assert.Equal(500, _desk.Windows[2].Bounds.Width);
        Assert.True(Run("pause", 0));
        Assert.True(_host.Paused);
        Assert.Equal(Original, _desk.Windows[1].Bounds);
        Assert.True(Run("pause", 0));
        Assert.False(_host.Paused);
        Assert.Equal(500, _desk.Windows[2].Bounds.Width);
        Assert.False(Run("nothing", 1));
        Enable();
        Assert.False(Run("pause", 0));

        bool Run(string command, nint window)
        {
            var done = TilingCommands.Run(_host, command, window);
            _desk.Run();
            return done;
        }
    }

    [Fact]
    public void ManyPausesDoNotUseUpTheAttempts()
    {
        _desk.Add(1);
        _desk.Add(2);
        Enable(A);
        for (var cycle = 0; cycle < 4; cycle++)
        {
            _host.SetPaused(true);
            _desk.Run();
            _host.SetPaused(false);
            _desk.Run();
            Assert.Equal(500, _desk.Windows[1].Bounds.Width);
            Assert.Equal(500, _desk.Windows[2].Bounds.Width);
        }
    }

    /// <summary>A is unplugged: Windows moves its window to B and says so only afterwards.</summary>
    private void UnplugA()
    {
        _desk.Windows.Displays = [B];
        _desk.Monitors[1] = B.Handle;
        _desk.Send(WindowEvents.LocationChange, 1);
        _desk.Run();
        _desk.TopologyChanged();
        _desk.Run();
    }

    private void PlugAIn()
    {
        _desk.Windows.Displays = [A, B];
        _desk.TopologyChanged();
        _desk.Run();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWindowGoesBackToItsDisplayWhenThatReturns(bool bothTiled)
    {
        _desk.Add(1);
        _desk.Add(2, B.Handle).Bounds = Original with { X = 1010 };
        Enable(bothTiled ? [A, B] : [A]);
        _desk.Windows.Front = 1;
        var second = _desk.Windows[2].Bounds;
        for (var round = 0; round < 2; round++)
        {
            UnplugA();
            Assert.InRange(_desk.Windows[1].Bounds.X, B.Work.X, B.Work.X + B.Work.Width - 1);
            PlugAIn();
            Assert.Equal(A.Work, _desk.Windows[1].Bounds);
            Assert.Equal(second, _desk.Windows[2].Bounds);
        }
        Enable();
        Assert.Equal(Original, _desk.Windows[1].Bounds);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWindowThePersonMovedWhileItsDisplayWasGoneStays(bool bothTiled)
    {
        _desk.Add(1);
        _desk.Add(2, B.Handle);
        Enable(bothTiled ? [A, B] : [A]);
        UnplugA();
        var moved = new Int32Rect(1020, 30, 500, 300);
        _desk.Send(WindowEvents.MoveSizeStart, 1);
        _desk.Windows[1].Bounds = moved;
        _desk.Send(WindowEvents.MoveSizeEnd, 1);
        _desk.Run();
        PlugAIn();
        Assert.Equal(moved, _desk.Windows[1].Bounds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATiledWindowThePersonMaximizedStaysSoAndGetsItsOldRestorePlace(bool displayChange)
    {
        var window = _desk.Add(1);
        Enable(A);
        (window.Normal, window.Traits, window.Bounds) = (window.Bounds, WindowTraits.Maximized, new(-8, -8, 1016, 716));
        _desk.Send(WindowEvents.LocationChange, 1);
        _desk.Run();
        if (displayChange)
        {
            _desk.TopologyChanged();
            _desk.Run();
        }
        Enable();
        Assert.True(window.Traits.HasFlag(WindowTraits.Maximized));
        Assert.Equal(Original, window.Normal);
        Assert.False(File.Exists(_journal));
    }

    [Fact]
    public void CommandsInQuickSuccessionActOnTheNewLayout()
    {
        _desk.Add(1);
        _desk.Add(2);
        _desk.Add(3);
        Enable(A);
        Assert.True(_host.Swap(1, TilingDirection.Right));
        Assert.True(_host.Swap(1, TilingDirection.Right));
        _desk.Run();
        Assert.Equal([2, 3, 1], _desk.Windows.All.OrderBy(pair => pair.Value.Bounds.X).Select(pair => (int)pair.Key));
        var width = _desk.Windows[1].Bounds.Width;
        Assert.True(_host.Resize(1, TilingDirection.Left, 0.05));
        Assert.True(_host.Resize(1, TilingDirection.Left, 0.05));
        _desk.Run();
        Assert.True(_desk.Windows[1].Bounds.Width >= width + 60, "Both presses count.");
        width = _desk.Windows[1].Bounds.Width;
        Assert.True(_host.Swap(1, TilingDirection.Left));
        Assert.True(_host.Resize(1, TilingDirection.Left, 0.05));
        _desk.Run();
        Assert.Equal([2, 1, 3], _desk.Windows.All.OrderBy(pair => pair.Value.Bounds.X).Select(pair => (int)pair.Key));
    }

    [Fact]
    public void ACommandRightAfterAWindowClosedDoesNothing()
    {
        _desk.Add(1);
        _desk.Add(2);
        Enable(A);
        _desk.Windows.All.Remove(2);
        _desk.Send(WindowEvents.Destroy, 2);
        Assert.False(_host.Focus(1, TilingDirection.Right));
        Assert.False(_host.Resize(1, TilingDirection.Right, 0.05));
        _desk.Run();
        Assert.Equal(A.Work, _desk.Windows[1].Bounds);
    }

    [Fact]
    public void AWindowThatCannotBeReadForAMomentKeepsItsSlot()
    {
        _desk.Add(1);
        _desk.Add(2);
        _desk.Add(3);
        Enable(A);
        var slot = _desk.Windows[2].Bounds;
        _desk.Excluded.Add(2);
        _desk.Send(WindowEvents.Foreground, 2);
        _desk.Run();
        Assert.Equal(slot, _desk.Windows[2].Bounds);
        Assert.True(_mover.Has(2, MoveSource.Tiling));
        _desk.Excluded.Remove(2);
        _desk.Send(WindowEvents.Foreground, 2);
        _desk.Run();
        Assert.Equal(slot, _desk.Windows[2].Bounds);
    }

    [Theory]
    [InlineData("c2ddea6866f24cf982641bfd00fbbbac", true)]
    [InlineData("bb64d5b74de34ab2a87cdb7601aea7dc", true)]
    [InlineData("0f8fad5bd9cb469fa16570867728950e", false)]
    public void AWindowShownOnAllDesktopsIsToldByItsDesktopId(string desktop, bool pinned) =>
        Assert.Equal(pinned, TilingDesktop.OnAllDesktops(desktop));

    [Theory]
    [InlineData(true, true)]   // Win+arrow: Windows arranges it in place
    [InlineData(false, true)]  // Win+Shift+arrow onto a display that tiles
    [InlineData(false, false)] // Win+Shift+arrow onto one that does not
    public void AMoveWithTheWindowsKeysFloatsTheWindow(bool arranged, bool otherTiled)
    {
        _desk.Add(1);
        _desk.Add(2);
        Enable(otherTiled ? [A, B] : [A]);
        _desk.Windows.Front = 1;
        var keys = arranged ? new Int32Rect(500, 0, 500, 700) : new Int32Rect(1050, 40, 500, 400);
        _desk.Windows[1].Arranged = arranged;
        if (!arranged) _desk.Monitors[1] = B.Handle;
        _desk.Windows[1].Bounds = keys;
        _desk.Send(WindowEvents.LocationChange, 1);
        _desk.Run();
        Assert.Equal(keys, _desk.Windows[1].Bounds);
        Assert.False(_mover.Has(1, MoveSource.Tiling));
        Assert.Equal(A.Work, _desk.Windows[2].Bounds);
    }

    [Fact]
    public void AWindowThatMovesItselfOnItsDisplayIsPutBackIntoItsTile()
    {
        _desk.Add(1);
        Enable(A);
        _desk.Windows.Front = 1;
        _desk.Windows[1].Bounds = Original;
        _desk.Send(WindowEvents.LocationChange, 1);
        _desk.Run();
        Assert.Equal(A.Work, _desk.Windows[1].Bounds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADisplayGoneAndBackBeforeALayoutKeepsItsWindows(bool busy)
    {
        _desk.Add(1);
        _desk.Add(2, B.Handle).Bounds = Original with { X = 1010 };
        Enable(A, B);
        var second = _desk.Windows[2].Bounds;
        _desk.Busy = busy; // locked, or a full-screen app: no layout runs
        _desk.Windows.Displays = [B];
        (_desk.Monitors[1], _desk.Windows[1].Bounds) = (B.Handle, Original with { X = 1010 });
        _desk.TopologyChanged();
        if (busy) _desk.Run();
        _desk.Windows.Displays = [A, B];
        _desk.TopologyChanged();
        _desk.Busy = false;
        _desk.StateChanged();
        _desk.Run();
        Assert.Equal(A.Work, _desk.Windows[1].Bounds);
        Assert.Equal(second, _desk.Windows[2].Bounds);
    }

    [Theory]
    [InlineData((int)WindowTraits.Minimized)]
    [InlineData((int)WindowTraits.Maximized)]
    [InlineData((int)WindowTraits.Cloaked)]
    public void ATileOutOfSightOverADisplayChangeIsNotTakenForAMoveOnItsReturn(int traits)
    {
        var window = _desk.Add(1);
        Enable(A);
        window.Traits = (WindowTraits)traits;
        _desk.Send(WindowEvents.LocationChange, 1);
        _desk.Run();
        _desk.TopologyChanged();
        _desk.Run();
        // Windows shows it again on the other display.
        (window.Traits, window.Bounds, _desk.Monitors[1], _desk.Windows.Front) = (0, Original with { X = 1010 }, B.Handle, 1);
        _desk.Send(WindowEvents.LocationChange, 1);
        _desk.Run();
        Assert.Equal(A.Work, window.Bounds);
        Enable();
        Assert.Equal(Original, window.Bounds);
    }

    [Fact]
    public void DisplayChangesDoNotUseUpTheAttempts()
    {
        var window = _desk.Add(1);
        Enable(A);
        for (var change = 0; change < 4; change++)
        {
            window.Bounds = Original; // Windows moves it
            _desk.TopologyChanged();
            _desk.Run();
            Assert.Equal(A.Work, window.Bounds);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFloatedWindowIsTheDisplayMemorysAgain(bool refusing)
    {
        var window = _desk.Add(1);
        if (refusing) window.Takes = asked => asked with { Width = 730 };
        Enable(A);
        if (!refusing)
        {
            Assert.True(_mover.TilingOwns((nint)1));
            _host.Float(1);
            _desk.Run();
        }
        Assert.False(_mover.TilingOwns((nint)1));
        var home = new Int32Rect(1010, 40, 400, 300);
        Assert.Equal(MoveResult.Moved, _mover.PlaceAgain(1, new(false, home, home), MoveSource.DisplayRestore));
        window.Takes = asked => asked;
        _host.Retile(1);
        _desk.Run();
        Assert.True(_mover.TilingOwns((nint)1));
    }

    /// <summary>A floated window that is to go back, and cannot yet, is still tiling's.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFloatedWindowStillToBePutBackStaysTilings(bool turnedOff)
    {
        var window = _desk.Add(1);
        Enable(A);
        _host.Float(1);
        _desk.Run();
        window.Traits = WindowTraits.Hung;
        if (turnedOff) Enable();
        else
        {
            _host.SetPaused(true);
            _desk.Run();
        }
        Assert.True(_mover.TilingOwns((nint)1));
    }

    [Fact]
    public void ADragOfAFloatedWindowStaysAfterSleepAndTurningOff()
    {
        var window = _desk.Add(1);
        Enable(A);
        _host.Float(1);
        _desk.Run();
        var moved = new Int32Rect(120, 90, 500, 300);
        _desk.Send(WindowEvents.MoveSizeStart, 1);
        window.Bounds = moved;
        _desk.Send(WindowEvents.MoveSizeEnd, 1);
        _desk.Run();
        _desk.SleepChanged(true);
        _desk.SleepChanged(false);
        _desk.Run();
        Enable();
        Assert.Equal(moved, window.Bounds);
    }

    /// <summary>A pause puts the window back onto a display that is there; its place on the gone one is not lost with that.</summary>
    [Fact]
    public void APauseWhileItsDisplayIsGoneKeepsThePlaceFromBeforeTiling()
    {
        _desk.Add(1);
        Enable(A, B);
        UnplugA();
        _host.SetPaused(true);
        _desk.Run();
        _host.SetPaused(false);
        _desk.Run();
        PlugAIn();
        Assert.Equal(A.Work, _desk.Windows[1].Bounds);
        Enable();
        Assert.Equal(Original, _desk.Windows[1].Bounds);
    }

    private sealed class Desk : ITilingDesktop
    {
        internal readonly WindowMoverTests.FakeWindows Windows = new();
        internal readonly Dictionary<nint, nint> Monitors = [];
        internal readonly Dictionary<nint, string> Desktops = [];
        internal readonly HashSet<nint> Excluded = [];
        internal readonly Dictionary<nint, (uint First, uint Last, WindowEvents.Callback Callback)> Hooks = [];
        internal readonly List<Timer> Timers = [];
        internal readonly WindowEvents Events;
        internal readonly HashSet<nint> FloatRules = [];
        internal uint? RejectHook;
        internal int Watches;
        internal Action TopologyChanged = () => { }, StateChanged = () => { };
        internal Action<bool> SleepChanged = _ => { };
        private int _number;

        internal Desk() => Events = new((first, last, callback, _) =>
        {
            if (first == RejectHook) return 0;
            var number = ++_number;
            Hooks.Add(number, (first, last, callback));
            return number;
        }, hook => Hooks.Remove(hook), window => window);

        internal WindowMoverTests.FakeWindows.Window Add(nint window, nint monitor = 100, string desktop = "first")
        {
            Monitors[window] = monitor;
            Desktops[window] = desktop;
            return Windows.All[window] = new() { Bounds = Original };
        }

        public IEnumerable<nint> Shown() => Windows.All.Keys;
        public TilingWindow? Read(nint window) => Excluded.Contains(window) ? null : new(Monitors[window], Desktops[window]);
        public uint Dpi(Display display) => display.Handle == 200 ? 144u : 96u;
        public bool Busy { get; set; }
        public nint Dragged { get; set; }

        public IDisposable Watch(Action topology, Action state, Action<bool> sleep)
        {
            Watches++;
            (TopologyChanged, StateChanged, SleepChanged) = (topology, state, sleep);
            return new Subscription(() => Watches--);
        }

        internal IDisposable After(TimeSpan time, Action action)
        {
            var item = new Timer(Windows.Now + (long)time.TotalMilliseconds, action, Timers);
            Timers.Add(item);
            return item;
        }

        internal void Run()
        {
            for (int i = 0; Timers.Count > 0; i++)
            {
                Assert.True(i < 100, "The layout did not settle.");
                Step();
            }
        }

        internal void Step()
        {
            var next = Timers.MinBy(timer => timer.At)!;
            Windows.Now = Math.Max(next.At, Windows.Now);
            next.Dispose();
            next.Run();
        }

        internal void Send(uint kind, nint window)
        {
            foreach (var (key, (first, last, callback)) in Hooks.ToArray())
                if (kind >= first && kind <= last) callback(key, kind, window, 0, 0, 0, 0);
        }

        internal sealed record Timer(long At, Action Run, List<Timer> All) : IDisposable
        {
            public void Dispose() => All.Remove(this);
        }

        private sealed class Subscription(Action remove) : IDisposable
        {
            public void Dispose() => remove();
        }
    }
}
