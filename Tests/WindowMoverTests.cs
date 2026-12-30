using System.IO;
using System.Windows;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public sealed class WindowMoverTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dh-mover-" + Guid.NewGuid().ToString("N"));
    private readonly FakeWindows _windows = new();
    private string Journal => Path.Combine(_folder, "window-places.txt");

    public WindowMoverTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, true);

    private WindowMover Mover() => new(_windows, Journal, () => _windows.Now);

    private static readonly Int32Rect Start = new(100, 100, 800, 600), Left = new(0, 0, 960, 1040), Right = new(960, 0, 960, 1040);

    /// <summary>Windows as the mover sees them: a rectangle with an invisible border around the visible frame.</summary>
    internal sealed class FakeWindows : IWindowSystem
    {
        internal sealed class Window
        {
            internal long Started = 1;
            internal WindowTraits Traits;
            internal Int32Rect Bounds = Start;
            internal Func<Int32Rect, int> Border = _ => 0; // left, right and bottom, like Windows 11's resize border
            internal int Moves;
            internal bool Refuses, FixedSize, Arranged;
            /// <summary>Where the window goes when a place is asked of it: a program may choose its own.</summary>
            internal Func<Int32Rect, Int32Rect> Takes = asked => asked;
            internal Action? BeforeMove;
            internal Int32Rect? Normal; // the restore rectangle, when it is not the window's own
            internal bool PutBackOntoMaximized; // asked to maximize a window that is maximized already
            internal int TakesMilliseconds;
            /// <summary>A put back is only posted: the window shows it at <see cref="Arrive"/>.</summary>
            internal bool Later;
            /// <summary>A put back is queued and the program then rejects it: the call says yes and nothing happens.</summary>
            internal bool Ignores;
            private Int32Rect? _posted;
            internal void Post(Int32Rect bounds) => _posted = bounds;
            internal void Arrive() => Bounds = _posted!.Value;
            /// <summary>How long the program takes to answer what is sent to it.</summary>
            internal int AnswersAfter;
            /// <summary>When the program carries out a posted move.</summary>
            internal Action<Action> Lands = move => move();
        }

        internal readonly Dictionary<nint, Window> All = new() { [1] = new(), [2] = new() };
        internal Window this[nint window] => All[window];

        public WindowId? Identify(nint window) => All.TryGetValue(window, out var w) ? new(window, w.Started) : null;
        public WindowTraits Traits(nint window) => Traits(window, 200);
        public bool Sizable(nint window) => !All[window].FixedSize;
        public bool Arranged(nint window) => All[window].Arranged;

        /// <summary>As the real call: it waits for the answer, and a program that gives none in time counts as hung.</summary>
        public WindowTraits Traits(nint window, int ping)
        {
            var w = All[window];
            if (ping == 0) return w.Traits;
            Now += Math.Min(ping, w.AnswersAfter);
            return w.AnswersAfter > ping ? w.Traits | WindowTraits.Hung : w.Traits;
        }

        public (Int32Rect Bounds, Int32Rect Frame)? Rects(nint window)
        {
            var w = All[window];
            var border = w.Border(w.Bounds);
            return (w.Bounds, new(w.Bounds.X + border, w.Bounds.Y, w.Bounds.Width - 2 * border, w.Bounds.Height - border));
        }

        public WindowPlace? Place(nint window) =>
            new(All[window].Traits.HasFlag(WindowTraits.Maximized), All[window].Bounds, All[window].Normal ?? All[window].Bounds);
        public void Unmaximize(nint window)
        {
            All[window].Traits &= ~WindowTraits.Maximized;
            if (All[window].Normal is { } normal) All[window].Bounds = normal; // Windows puts it back on its restore rectangle
        }

        public bool Post(nint window, Int32Rect bounds)
        {
            var w = All[window];
            w.BeforeMove?.Invoke();
            w.Moves++;
            if (!w.Refuses) w.Lands(() => w.Bounds = w.Takes(bounds));
            return true;
        }

        public bool SetBounds(nint window, Int32Rect bounds)
        {
            var w = All[window];
            w.BeforeMove?.Invoke();
            w.Moves++;
            Now += w.Refuses ? 200 : Math.Min(200, w.AnswersAfter); // the real call waits for the change and the answer
            if (w.Refuses) return false;
            var before = w.Bounds;
            w.Bounds = w.Takes(bounds);
            return w.Bounds == bounds || w.Bounds != before; // as the real call: a move that changes nothing is not seen
        }

        public bool PutBack(nint window, WindowPlace place)
        {
            var w = All[window];
            Now += w.TakesMilliseconds;
            if (w.Refuses) return false;
            if (w.Ignores) return true;
            if (w.Traits.HasFlag(WindowTraits.Minimized)) w.Normal = place.Normal; // it stays minimized and returns there
            w.PutBackOntoMaximized |= place.Maximized && w.Traits.HasFlag(WindowTraits.Maximized);
            if (place.Maximized && w.Traits.HasFlag(WindowTraits.Maximized))
            {
                w.Normal = place.Normal;
                return true;
            }
            if (w.Later) w.Post(place.Bounds);
            else w.Bounds = place.Bounds;
            // Windows activates a window it maximizes.
            if (place.Maximized) { w.Traits |= WindowTraits.Maximized; Front = window; }
            else w.Traits &= ~WindowTraits.Maximized;
            return true;
        }

        internal static readonly Display Primary = new(100, "A", new(0, 0, 1920, 1040), true);
        internal Display[] Displays = [Primary];
        internal nint Front;
        internal long Now;
        public Display[] Screens() => Displays;
        public nint Foreground() => Front;
        public void Activate(nint window) => Front = window;
    }

    // ---- The border ----

    /// <summary>The invisible resize border of a Windows 11 window at 100, 150 and 200 percent: left, right and bottom, none on top.</summary>
    [Theory]
    [InlineData(7)]
    [InlineData(11)]
    [InlineData(14)]
    public void TheVisibleFrameLandsWhereAsked(int border)
    {
        var window = new Int32Rect(100, 100, 800, 600);
        var frame = new Int32Rect(100 + border, 100, 800 - 2 * border, 600 - border);
        Assert.Equal(new Int32Rect(960 - border, 0, 960 + 2 * border, 1040 + border), WindowMover.Outer(Right, window, frame));

        _windows[1].Border = _ => border;
        Assert.Equal(MoveResult.Moved, Mover().Move(1, Right, MoveSource.Tiling));
        Assert.Equal(Right, _windows.Rects(1)!.Value.Frame);
        Assert.Equal(1, _windows[1].Moves);
    }

    [Fact]
    public void ABorderThatChangesOnTheOtherDisplayIsMeasuredAgain()
    {
        _windows[1].Border = bounds => bounds.X < 900 ? 7 : 11; // 100 percent on the left display, 150 percent on the right one
        Assert.Equal(MoveResult.Moved, Mover().Move(1, Right, MoveSource.Tiling));
        Assert.Equal(Right, _windows.Rects(1)!.Value.Frame);
        Assert.Equal(2, _windows[1].Moves);
    }

    [Fact]
    public void AWindowThatDoesNotGoIsTriedThreeTimesAtMost()
    {
        var window = _windows[1];
        window.Takes = asked => asked with { X = asked.X + 10 * window.Moves }; // somewhere else each time, never there
        Assert.Equal(MoveResult.Failed, Mover().Move(1, Right, MoveSource.Tiling));
        Assert.Equal(3, _windows[1].Moves);
    }

    [Theory]
    [InlineData(nameof(WindowTraits.Hidden))]
    [InlineData(nameof(WindowTraits.Cloaked))]
    [InlineData(nameof(WindowTraits.Minimized))]
    [InlineData(nameof(WindowTraits.FullScreen))]
    [InlineData(nameof(WindowTraits.Elevated))]
    [InlineData(nameof(WindowTraits.Hung))]
    [InlineData(nameof(WindowTraits.Parked))]
    [InlineData(nameof(WindowTraits.Own))]
    public void SomeWindowsAreLeftAlone(string trait)
    {
        _windows[1].Traits = Enum.Parse<WindowTraits>(trait);
        Assert.Equal(MoveResult.Skipped, Mover().Move(1, Right, MoveSource.User));
        Assert.Equal(0, _windows[1].Moves);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void AWindowThatIsGoneOrAnEmptyPlaceMovesNothing()
    {
        var mover = Mover();
        Assert.Equal(MoveResult.Skipped, mover.Move(99, Right, MoveSource.Tiling));
        Assert.Equal(MoveResult.Skipped, mover.Move(1, Int32Rect.Empty, MoveSource.Tiling));
        Assert.Equal(0, _windows[1].Moves);
    }

    [Fact]
    public void AWindowAlreadyInPlaceIsNotTouched()
    {
        Assert.Equal(MoveResult.Moved, Mover().Move(1, Start, MoveSource.Tiling));
        Assert.Equal(0, _windows[1].Moves);
        Assert.False(File.Exists(Journal));
    }

    // ---- The order ----

    [Fact]
    public void TheOrderIsUserRevealDisplayRestoreTabGroupTilingStartPositionSlideBack() =>
        Assert.Equal([MoveSource.SlideBack, MoveSource.StartPosition, MoveSource.Tiling, MoveSource.TabGroup, MoveSource.DisplayRestore, MoveSource.Reveal, MoveSource.User],
            Enum.GetValues<MoveSource>().Order());

    [Fact]
    public void ALowerOneDoesNothingWhileAHigherOneOwnsTheWindow()
    {
        var mover = Mover();
        mover.Hold(1, MoveSource.TabGroup);
        Assert.Equal(MoveResult.Outranked, mover.Move(1, Right, MoveSource.Tiling));
        Assert.Equal(MoveResult.Outranked, mover.Move(1, Right, MoveSource.SlideBack));
        Assert.Equal(0, _windows[1].Moves);
        Assert.Equal(MoveResult.Moved, mover.Move(2, Right, MoveSource.Tiling)); // only that window is owned
        Assert.Equal(MoveResult.Moved, mover.Move(1, Right, MoveSource.TabGroup));
        Assert.Equal(MoveResult.Moved, mover.Move(1, Left, MoveSource.DisplayRestore));

        mover.Hold(1, MoveSource.User);
        Assert.Equal(MoveResult.Outranked, mover.Move(1, Right, MoveSource.DisplayRestore));
        mover.Release(1, MoveSource.User);
        Assert.Equal(MoveResult.Outranked, mover.Move(1, Right, MoveSource.Tiling)); // the tab group still holds it
        mover.Release(1, MoveSource.TabGroup);
        Assert.Equal(MoveResult.Moved, mover.Move(1, Right, MoveSource.Tiling));
    }

    [Fact]
    public void ASlideBackDoesNotRestoreAMaximizedWindow()
    {
        _windows[1].Traits = WindowTraits.Maximized; // maximized after the slide last looked
        Assert.Equal(MoveResult.Skipped, Mover().Move(1, Right, MoveSource.SlideBack));
        Assert.Equal(WindowTraits.Maximized, _windows[1].Traits);
        Assert.Equal(0, _windows[1].Moves);
    }

    [Fact]
    public void AWindowBeingDraggedBelongsToTheUser()
    {
        _windows[1].Traits = WindowTraits.Dragged;
        Assert.Equal(MoveResult.Outranked, Mover().Move(1, Right, MoveSource.DisplayRestore));
        Assert.Equal(0, _windows[1].Moves);
        Assert.Equal(MoveResult.Moved, Mover().Move(1, Right, MoveSource.User));
    }

    [Fact]
    public void AHoldDoesNotPassToAnotherWindowWithTheSameHandle()
    {
        var mover = Mover();
        mover.Hold(1, MoveSource.User);
        _windows[1].Started = 2;
        Assert.Equal(MoveResult.Moved, mover.Move(1, Right, MoveSource.Tiling));
    }

    [Fact]
    public void ARuleIsAppliedOncePerWindow()
    {
        var mover = Mover();
        Assert.True(mover.FirstTime(1, "start"));
        Assert.False(mover.FirstTime(1, "start")); // back from another virtual desktop
        Assert.True(mover.FirstTime(1, "other"));
        Assert.True(mover.FirstTime(2, "start"));
        _windows[1].Started = 2;
        Assert.True(mover.FirstTime(1, "start")); // a new program got the old handle
        Assert.False(mover.FirstTime(99, "start"));
    }

    // ---- What the review found ----

    [Theory]
    [InlineData("off")]
    [InlineData("exit")]
    [InlineData("crash")]
    public void APlaceOnNoDisplayIsBroughtOntoOne(string way)
    {
        _windows.Displays = [FakeWindows.Primary, new(200, "B", new(1920, 0, 1920, 1040), false)];
        _windows[1].Bounds = new(2500, 100, 800, 600); // on the second display
        var mover = Mover();
        mover.Move(1, Right, MoveSource.Tiling);
        _windows.Displays = [FakeWindows.Primary]; // unplugged

        if (way == "off") mover.PutBack(MoveSource.Tiling);
        else if (way == "exit") mover.PutBackAll();
        else Mover().RecoverAfterCrash();

        Assert.Equal(new Int32Rect(560, 220, 800, 600), _windows[1].Bounds);
    }

    [Fact]
    public void APlaceOnADisplayThatIsStillThereIsKept()
    {
        _windows.Displays = [FakeWindows.Primary, new(200, "B", new(1920, 0, 1920, 1040), false)];
        _windows[1].Bounds = new(2500, 100, 800, 600);
        var mover = Mover();
        mover.Move(1, Right, MoveSource.Tiling);
        mover.PutBackAll();
        Assert.Equal(new Int32Rect(2500, 100, 800, 600), _windows[1].Bounds);
    }

    private static readonly Int32Rect Theirs = new(300, 200, 700, 500);

    /// <summary>What the person does to a window after a feature has moved it.</summary>
    private void Person(string did)
    {
        var window = _windows[1];
        if (did == "moved") window.Bounds = Theirs;
        else if (did == "sized") window.Bounds = Right with { Width = 600 };
        else if (did == "maximized") { window.Traits = WindowTraits.Maximized; window.Normal = window.Bounds; window.Bounds = new(-8, -8, 1936, 1056); }
        else { window.Traits = WindowTraits.Minimized; window.Normal = Theirs; window.Bounds = new(-32000, -32000, 160, 28); } // moved, then minimized
    }

    [Theory]
    [InlineData("moved", false)]
    [InlineData("sized", false)]
    [InlineData("maximized", false)]
    [InlineData("moved and minimized", false)]
    [InlineData("moved", true)]
    [InlineData("maximized", true)]
    public void AWindowThePersonChangedSinceStaysWhereThePersonPutIt(string did, bool afterACrash)
    {
        var mover = Mover();
        mover.Move(1, Right, MoveSource.Tiling);
        Person(did);
        var (bounds, traits) = (_windows[1].Bounds, _windows[1].Traits);

        if (afterACrash) Mover().RecoverAfterCrash();
        else mover.PutBack(MoveSource.Tiling);

        Assert.Equal((bounds, traits), (_windows[1].Bounds, _windows[1].Traits));
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void AfterARevealADisplayChangeStillForgetsWhereTilingLeftTheWindow()
    {
        var mover = Mover();
        mover.Move(1, Right, MoveSource.Tiling);
        var before = new Dictionary<nint, WindowPlace> { [1] = _windows.Place(1)! };
        mover.Move(1, Left, MoveSource.Reveal);
        mover.PutBack(MoveSource.Reveal, before);

        mover.ForgetLeft(MoveSource.Tiling);
        _windows[1].Bounds = Theirs; // Windows moved it
        mover.PutBack(MoveSource.Tiling);

        Assert.Equal(Start, _windows[1].Bounds);
    }

    [Fact]
    public void AWindowThatWasOnlyMinimizedOrParkedStillGoesBack()
    {
        var mover = Mover();
        mover.Move(1, Right, MoveSource.Tiling);
        mover.Move(2, Right, MoveSource.Tiling);
        _windows[1].Traits = WindowTraits.Minimized;
        (_windows[1].Normal, _windows[1].Bounds) = (Right, new(-32000, -32000, 160, 28));
        _windows[2].Traits = WindowTraits.Parked;
        _windows[2].Bounds = Right with { X = -32000 };

        Mover().RecoverAfterCrash();

        Assert.Equal(Start, _windows[1].Bounds);
        Assert.Equal(Start, _windows[2].Bounds);
    }

    [Fact]
    public void TheJournalKeepsWhereTheMoverLeftTheWindow()
    {
        Mover().Move(1, Right, MoveSource.Tiling);
        Assert.Equal("1 1 4 2 0 100 100 800 600 100 100 800 600 960 0 960 1040 960 0 960 1040", File.ReadAllLines(Journal).Single());
    }

    [Fact]
    public void AMoveTheProgramDidNotTakeIsNotTriedAgain()
    {
        _windows[1].Refuses = true;
        _windows[1].BeforeMove = () => _windows[1].Traits = WindowTraits.Hung; // the program stops answering
        Assert.Equal(MoveResult.Failed, Mover().Move(1, Right, MoveSource.Tiling));
        Assert.Equal(1, _windows[1].Moves);
        Assert.Equal(13, File.ReadAllLines(Journal).Single().Split(' ').Length); // where it ends up is not known: it goes back anyway
    }

    [Theory]
    [InlineData("moved", 1)]
    [InlineData("maximized", 1)]
    [InlineData("moved", 2)] // tiled a second time, the window does not change at all
    [InlineData("maximized", 2)]
    public void AWindowThatSettledOnItsOwnSizeStaysWhereThePersonPutIt(string did, int times)
    {
        _windows[1].Takes = asked => asked with { Width = Math.Max(asked.Width, 940) }; // the program's smallest width
        var mover = Mover();
        for (var time = 0; time < times; time++)
            Assert.Equal(MoveResult.Failed, mover.Move(1, new(0, 0, 640, 1040), MoveSource.Tiling));
        Person(did);
        var (bounds, traits) = (_windows[1].Bounds, _windows[1].Traits);

        mover.PutBack(MoveSource.Tiling);

        Assert.Equal((bounds, traits), (_windows[1].Bounds, _windows[1].Traits));
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void PuttingBackManySlowWindowsStopsInTimeAndKeepsTheRest()
    {
        var mover = Mover();
        for (var window = 1; window <= 12; window++)
        {
            _windows.All[window] = new() { TakesMilliseconds = 500 };
            mover.Move(window, Right, MoveSource.Tiling);
        }

        mover.PutBackAll();

        Assert.InRange(_windows.Now, 1, 2000);
        var left = File.ReadAllLines(Journal).Length;
        Assert.InRange(left, 8, 11);
        mover.PutBack(MoveSource.Tiling); // the next time goes on with the rest
        Assert.InRange(_windows.Now, 1, 4000);
        Assert.InRange(File.ReadAllLines(Journal).Length, 1, left - 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NothingIsPutBackWhileTheSessionEnds(bool sessionEnds)
    {
        var mover = Mover();
        mover.Move(1, Right, MoveSource.Tiling);
        mover.PutBackAtExit(sessionEnds);
        Assert.Equal(sessionEnds ? Right : Start, _windows[1].Bounds);
        Assert.Equal(sessionEnds, File.Exists(Journal)); // the next start reads it
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PuttingBackMaximizedWindowsLeavesTheFocusWhereItWas(bool featureOff)
    {
        var mover = Mover();
        _windows[1].Traits = _windows[2].Traits = WindowTraits.Maximized;
        mover.Move(1, Right, MoveSource.Tiling);
        mover.Move(2, Left, MoveSource.Tiling);
        _windows.Front = 7; // the window the person is in

        if (featureOff) mover.PutBack(MoveSource.Tiling);
        else mover.PutBackAll();

        Assert.True(_windows[2].Traits.HasFlag(WindowTraits.Maximized));
        Assert.Equal(7, _windows.Front);
    }

    // ---- The journal ----

    [Fact]
    public void TheOldPlaceIsOnDiskBeforeTheFirstMove()
    {
        string? atTheFirstMove = null;
        _windows[1].BeforeMove = () => atTheFirstMove ??= File.ReadAllText(Journal);
        Mover().Move(1, Right, MoveSource.Tiling);
        Assert.StartsWith("1 1 4 2 0 100 100 800 600 100 100 800 600", atTheFirstMove);
    }

    [Fact]
    public void NothingMovesWhenTheOldPlaceCannotBeWritten()
    {
        Directory.CreateDirectory(Journal); // the journal cannot be a file now
        Assert.Equal(MoveResult.Failed, Mover().Move(1, Right, MoveSource.Tiling));
        Assert.Equal(0, _windows[1].Moves);
    }

    [Fact]
    public void SwitchingAFeatureOffPutsItsWindowsBack()
    {
        var mover = Mover();
        mover.Move(1, Right, MoveSource.Tiling);
        mover.Move(1, Left, MoveSource.Tiling); // the old place stays the one from before the first move
        mover.Move(2, Left, MoveSource.StartPosition);

        mover.PutBack(MoveSource.Tiling);

        Assert.Equal(Start, _windows[1].Bounds);
        Assert.Equal(Left, _windows[2].Bounds);
        Assert.Single(File.ReadAllLines(Journal));
        mover.PutBack(MoveSource.StartPosition);
        Assert.Equal(Start, _windows[2].Bounds);
        Assert.False(File.Exists(Journal));
    }

    [Theory]
    [InlineData(nameof(MoveSource.StartPosition), false)] // tiling moved it since: it stays where tiling put it
    [InlineData(nameof(MoveSource.Tiling), true)]         // the last one that moved it: back to where it was
    public void AWindowTwoFeaturesMovedGoesBackWhenTheLastMoverIsSwitchedOff(string off, bool back)
    {
        var mover = Mover();
        mover.Move(1, Left, MoveSource.StartPosition);
        mover.Move(1, Right, MoveSource.Tiling);

        mover.PutBack(Enum.Parse<MoveSource>(off));

        Assert.Equal(back ? Start : Right, _windows[1].Bounds);
        mover.PutBackAll();
        Assert.Equal(Start, _windows[1].Bounds);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void WhatTheUserMovesStaysThere()
    {
        var mover = Mover();
        mover.Move(1, Right, MoveSource.Tiling);
        mover.Move(1, Left, MoveSource.User);
        mover.PutBackAll();
        Assert.Equal(Left, _windows[1].Bounds);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void AMaximizedWindowComesBackMaximized()
    {
        var mover = Mover();
        _windows[1].Traits = WindowTraits.Maximized;
        Assert.Equal(MoveResult.Moved, mover.Move(1, Right, MoveSource.Tiling));
        Assert.False(_windows[1].Traits.HasFlag(WindowTraits.Maximized));
        mover.PutBackAll();
        Assert.True(_windows[1].Traits.HasFlag(WindowTraits.Maximized));
    }

    [Fact]
    public void TheNextStartPutsBackWhatACrashLeft()
    {
        Mover().Move(1, Right, MoveSource.Tiling);
        Mover().Move(2, Right, MoveSource.SlideBack);
        _windows[1].Traits = WindowTraits.Parked; // parked off screen by the run that crashed: nobody else will bring it back
        _windows[2].Started = 2;                  // its program ended; the handle is another window's now

        Mover().RecoverAfterCrash();

        Assert.Equal(Start, _windows[1].Bounds);
        Assert.Equal(Right, _windows[2].Bounds);
        Assert.False(File.Exists(Journal));
    }

    [Theory]
    [InlineData(nameof(WindowTraits.Parked))]
    [InlineData(nameof(WindowTraits.Hidden))]
    [InlineData(nameof(WindowTraits.FullScreen))]
    [InlineData(nameof(WindowTraits.Elevated))]
    [InlineData(nameof(WindowTraits.Hung))]
    public void AWindowThatCannotBePutBackNowIsKeptForLater(string trait)
    {
        var mover = Mover();
        mover.Move(1, Right, MoveSource.Tiling);
        _windows[1].Traits = Enum.Parse<WindowTraits>(trait);

        mover.PutBack(MoveSource.Tiling);
        Assert.Equal(Right, _windows[1].Bounds);
        Assert.Single(File.ReadAllLines(Journal));

        _windows[1].Traits = WindowTraits.None;
        mover.PutBackAll();
        Assert.Equal(Start, _windows[1].Bounds);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void AnOwnedOrDraggedWindowIsNotPutBackUntilItIsFree()
    {
        var mover = Mover();
        mover.Move(1, Right, MoveSource.Tiling);
        mover.Hold(1, MoveSource.TabGroup);
        mover.PutBack(MoveSource.Tiling);
        Assert.Equal(Right, _windows[1].Bounds);

        mover.Release(1, MoveSource.TabGroup);
        _windows[1].Traits = WindowTraits.Dragged;
        mover.PutBack(MoveSource.Tiling);
        Assert.Equal(Right, _windows[1].Bounds);

        _windows[1].Traits = WindowTraits.None;
        mover.PutBack(MoveSource.Tiling);
        Assert.Equal(Start, _windows[1].Bounds);
    }

    [Fact]
    public void AWindowThatRefusesKeepsItsOldPlace()
    {
        var mover = Mover();
        mover.Move(1, Right, MoveSource.Tiling);
        _windows[1].Refuses = true;
        Assert.Equal(MoveResult.Failed, mover.Move(1, Left, MoveSource.Tiling));
        mover.PutBackAll();
        Assert.Single(File.ReadAllLines(Journal));

        _windows[1].Refuses = false;
        mover.PutBackAll();
        Assert.Equal(Start, _windows[1].Bounds);
        Assert.False(File.Exists(Journal));
    }

    // ---- A put back is only queued (release review findings 2 and 6) ----

    [Theory]
    [InlineData("off")]
    [InlineData("exit")]
    [InlineData("crash")]
    public void AReturnTheProgramRejectsKeepsItsLine(string way)
    {
        var mover = Mover();
        mover.Move(1, Right, MoveSource.Tiling);
        _windows[1].Ignores = true;

        if (way == "off") mover.PutBack(MoveSource.Tiling);
        else if (way == "exit") mover.PutBackAll();
        else Mover().RecoverAfterCrash();

        Assert.Equal(Right, _windows[1].Bounds);
        Assert.Single(File.ReadAllLines(Journal));
        _windows[1].Ignores = false;
        Mover().RecoverAfterCrash(); // the next start
        Assert.Equal(Start, _windows[1].Bounds);
        Assert.False(File.Exists(Journal));
    }

    [Theory]
    [InlineData(nameof(WindowTraits.Maximized))]
    [InlineData(nameof(WindowTraits.Minimized))]
    public void ARejectedReturnOfAMaximizedOrMinimizedWindowKeepsItsLine(string state)
    {
        var mover = Mover();
        if (state == nameof(WindowTraits.Maximized)) _windows[1].Traits = WindowTraits.Maximized;
        mover.Move(1, Right, MoveSource.Tiling);
        if (state == nameof(WindowTraits.Minimized))
            (_windows[1].Traits, _windows[1].Normal, _windows[1].Bounds) = (WindowTraits.Minimized, Right, new(-32000, -32000, 160, 28));
        _windows[1].Ignores = true;

        mover.PutBack(MoveSource.Tiling);
        Assert.Single(File.ReadAllLines(Journal));

        _windows[1].Ignores = false;
        mover.PutBack(MoveSource.Tiling);
        Assert.False(File.Exists(Journal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReturnTheProgramTakesLaterIsNotAskedAgain(bool nextStart)
    {
        var mover = Mover();
        mover.Move(1, Right, MoveSource.Tiling);
        mover.ForgetLeft(MoveSource.Tiling); // where it was left is not known
        _windows[1].Later = true;
        mover.PutBack(MoveSource.Tiling);
        Assert.Single(File.ReadAllLines(Journal));
        _windows[1].Arrive();
        _windows[1].Later = false;
        _windows[1].Bounds = Theirs; // and the person moves it then

        if (nextStart) Mover().RecoverAfterCrash();
        else mover.PutBackAll();

        Assert.Equal(Theirs, _windows[1].Bounds);
        Assert.False(File.Exists(Journal));
    }

    /// <summary>Also with a move before it: the source that lends the window keeps it until it is back.</summary>
    [Fact]
    public void AReturnToTheFeatureBeforeKeepsTheWindowUntilItIsThere()
    {
        var mover = Mover();
        mover.Move(1, Right, MoveSource.Tiling);
        var before = new Dictionary<nint, WindowPlace> { [1] = _windows.Place(1)! };
        mover.Move(1, Left, MoveSource.Reveal);
        _windows[1].Ignores = true;

        mover.PutBack(MoveSource.Reveal, before);
        Assert.True(mover.Has(1, MoveSource.Reveal));

        _windows[1].Ignores = false;
        mover.PutBack(MoveSource.Reveal, before);
        Assert.False(mover.Has(1, MoveSource.Reveal));
        Assert.Equal(Right, _windows[1].Bounds);
        mover.PutBack(MoveSource.Tiling);
        Assert.Equal(Start, _windows[1].Bounds);
    }

    /// <summary>Finding 4: after the wallpaper click the feature before owns the window again, also for a display change.</summary>
    [Fact]
    public void AMoveByHandAfterARevealSurvivesADisplayChange()
    {
        var mover = Mover();
        mover.Move(1, Right, MoveSource.StartPosition);
        var before = new Dictionary<nint, WindowPlace> { [1] = _windows.Place(1)! };
        mover.Move(1, Left, MoveSource.Reveal);
        mover.PutBack(MoveSource.Reveal, before);
        _windows[1].Bounds = Theirs;

        mover.ForgetLeft(MoveSource.Reveal);
        mover.PutBack(MoveSource.StartPosition);
        mover.PutBackAll();

        Assert.Equal(Theirs, _windows[1].Bounds);
    }

    /// <summary>Finding 6.</summary>
    [Fact]
    public void AWindowCommandForThePlaceTheWindowHasEndsTheRulesClaim()
    {
        var mover = Mover();
        mover.Move(1, Right, MoveSource.StartPosition);

        Assert.Equal(MoveResult.Moved, mover.Move(1, Right, MoveSource.User));
        mover.PutBack(MoveSource.StartPosition);
        mover.PutBackAll();

        Assert.Equal(Right, _windows[1].Bounds);
        Assert.False(File.Exists(Journal));
    }

    /// <summary>A return after a crash that was not seen keeps its line; what the person does with the window then counts.</summary>
    [Fact]
    public void AWindowMovedByHandAfterTheRecoveryDoesNotGoBackToTheOldPlace()
    {
        Mover().Move(1, Right, MoveSource.Tiling);
        _windows[1].Later = true;
        var mover = Mover();
        mover.RecoverAfterCrash();
        _windows[1].Later = false;
        _windows[1].Bounds = Theirs;

        var before = new Dictionary<nint, WindowPlace> { [1] = _windows.Place(1)! };
        mover.Move(1, Left, MoveSource.Reveal);
        mover.PutBack(MoveSource.Reveal, before);
        mover.PutBackAll();

        Assert.Equal(Theirs, _windows[1].Bounds);
    }

    /// <summary>The same return, with a window nobody has moved: it keeps the place from before the crash.</summary>
    [Theory]
    [InlineData("it arrives late, its display still gone")]
    [InlineData("rejected while minimized, then restored")]
    public void AReturnNotSeenKeepsItsPlaceWhenNobodyMovedTheWindow(string how)
    {
        Display[] both = [FakeWindows.Primary, new(200, "B", new(1920, 0, 1920, 1040), false)];
        var minimized = how.StartsWith("rejected", StringComparison.Ordinal);
        var home = minimized ? Start : new Int32Rect(2500, 100, 800, 600);
        _windows.Displays = both;
        _windows[1].Bounds = home;
        Mover().Move(1, Right, MoveSource.Tiling);
        if (minimized)
            (_windows[1].Traits, _windows[1].Normal, _windows[1].Bounds, _windows[1].Ignores) =
                (WindowTraits.Minimized, Right, new(-32000, -32000, 160, 28), true);
        else (_windows.Displays, _windows[1].Later) = ([FakeWindows.Primary], true);
        var mover = Mover();
        mover.RecoverAfterCrash();
        if (minimized) (_windows[1].Traits, _windows[1].Normal, _windows[1].Bounds, _windows[1].Ignores) = (0, null, Right, false);
        else
        {
            _windows[1].Arrive();
            _windows[1].Later = false;
        }

        var before = new Dictionary<nint, WindowPlace> { [1] = _windows.Place(1)! };
        mover.Move(1, Left, MoveSource.Reveal);
        mover.PutBack(MoveSource.Reveal, before);
        _windows.Displays = both;
        mover.PutBackAll();

        Assert.Equal(home, _windows[1].Bounds);
    }

    [Fact]
    public void ADamagedJournalIsReadAsFarAsItGoes()
    {
        File.WriteAllText(Journal, "nonsense\n1 1 4 2 0 5 6 700 500 5 6 700 500\n2 1 4 2 0 5 6 -1 500 5 6 700 500\n2 1 4 2 0 5 6 4294967295 500 5 6 700 500\n\n3 1 4");
        Mover().RecoverAfterCrash();
        Assert.Equal(new Int32Rect(5, 6, 700, 500), _windows[1].Bounds);
        Assert.Equal(Start, _windows[2].Bounds);
        Assert.False(File.Exists(Journal));
    }
}
