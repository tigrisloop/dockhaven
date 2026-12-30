using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The real calls behind <see cref="WindowMover"/> and Dockhaven Recovery, on windows of the test that nobody sees.</summary>
[Collection(Timed.Name)]
public class NativeWindowsTests
{
    [Fact]
    public void AWindowIsIdentifiedMovedAndPutBack() => Sta.Run(() =>
    {
        using var source = new HwndSource(new HwndSourceParameters("mover test")
            { WindowStyle = 0x00CF0000 /* overlapped, never shown */, PositionX = 120, PositionY = 130, Width = 640, Height = 480 });
        var window = source.Handle;
        var windows = new NativeWindows();

        using var process = Process.GetCurrentProcess();
        Assert.Equal(new WindowId(window, process.StartTime.ToFileTimeUtc()), windows.Identify(window));
        Assert.Null(windows.Identify(0));
        Assert.Equal(WindowTraits.Own | WindowTraits.Hidden, windows.Traits(window) & ~WindowTraits.Elevated);

        var place = windows.Place(window)!;
        Assert.False(place.Maximized);
        Assert.Equal((640, 480), (place.Bounds.Width, place.Bounds.Height));
        Assert.True(windows.SetBounds(window, new(300, 200, 500, 400)));
        Assert.Equal(new Int32Rect(300, 200, 500, 400), windows.Rects(window)!.Value.Bounds);
        Assert.True(windows.PutBack(window, place));
        Assert.Equal(place.Bounds, windows.Rects(window)!.Value.Bounds);
        Assert.True(windows.Traits(window).HasFlag(WindowTraits.Hidden)); // putting back shows nothing
    });

    /// <summary>
    /// Dockhaven Recovery is built on its own by the compiler Windows ships (C# 5). It is built here the same way and reads the
    /// journal the dock writes: the same program start time, the same pixels.
    /// </summary>
    [Fact]
    public void RecoveryPutsBackWhatTheDocksJournalHolds()
    {
        var folder = Path.Combine(Path.GetTempPath(), "dh-recovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var restore = Recovery();
            var journal = Path.Combine(folder, WindowMover.JournalName);
            Sta.Run(() =>
            {
                var previous = SetThreadDpiAwarenessContext(-4); // real pixels, as in the dock
                try
                {
                    // Shown, but far off every display and never active.
                    using var source = new HwndSource(new HwndSourceParameters("recovery test")
                    {
                        WindowStyle = 0x10CF0000 /* overlapped, visible */, ExtendedWindowStyle = 0x08000080 /* no activate, tool window */,
                        PositionX = -6000, PositionY = -6000, Width = 640, Height = 480
                    });
                    var window = source.Handle;
                    var windows = new NativeWindows();
                    var place = windows.Place(window)!;
                    var mover = new WindowMover(new OffScreenWindows(windows), journal);
                    Assert.Equal(MoveResult.Moved, mover.Move(window, new Int32Rect(-5000, -5000, 500, 400), MoveSource.Tiling));
                    Assert.NotEqual(place.Bounds, windows.Rects(window)!.Value.Bounds);
                    // A second window that is gone: its line must not be in the way.
                    File.AppendAllText(journal, "1 1 4 2 0 5 6 700 500 5 6 700 500" + Environment.NewLine);

                    restore.Invoke(null, [journal]);

                    Assert.Equal(place.Bounds, windows.Rects(window)!.Value.Bounds);
                    Assert.False(File.Exists(journal));
                }
                finally { SetThreadDpiAwarenessContext(previous); }
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData(false, false, false, 0, true)]
    [InlineData(true, false, false, 0x00C00000, false)]
    [InlineData(false, true, false, 0x00C00000, false)]
    [InlineData(false, false, true, 0, false)]
    [InlineData(false, false, true, 0x00C00000, true)]
    public void RecoveryLeavesElevatedDraggedAndFullScreenTilesAlone(bool elevated, bool dragged, bool covers, int style, bool allowed)
    {
        var check = RecoveryType.Value.GetMethod("CanRestoreTile", BindingFlags.Static | BindingFlags.NonPublic)!;
        Assert.Equal(allowed, check.Invoke(null, [elevated, dragged, covers, style]));
    }

    [Theory]
    [InlineData(true, 2, 100, true)]   // tiled, then maximized by the person
    [InlineData(true, 2, 300, false)]  // moved first, then maximized: it stays as it is
    [InlineData(true, 1, 100, false)]  // another feature moved it last
    [InlineData(false, 2, 100, false)]
    public void RecoveryGivesAMaximizedTileItsOldRestorePlace(bool maximized, int mover, int normalX, bool expected)
    {
        var check = RecoveryType.Value.GetMethod("KeepsMaximized", BindingFlags.Static | BindingFlags.NonPublic)!;
        long[] line = [1, 1, 4, mover, 0, 0, 0, 600, 400, 0, 0, 600, 400, 0, 0, 500, 700, 100, 0, 500, 700];
        Assert.Equal(expected, check.Invoke(null, [maximized, line, normalX, 0, normalX + 500, 700]));
    }

    /// <summary>A display for Dockhaven Recovery that is off every real one, so that no window of a test can be seen.</summary>
    private static readonly int[] Unseen = [-7000, -7000, -3000, -4000];

    private static readonly Lazy<Type> RecoveryType = new(() =>
    {
        var folder = Path.Combine(Path.GetTempPath(), "dh-recovery-build-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return CompileRecovery(folder).GetType("Recovery")!; // the loaded dll stays in the temporary folder
    });

    private static MethodInfo Recovery(int[]? display = null)
    {
        const BindingFlags any = BindingFlags.Static | BindingFlags.NonPublic;
        RecoveryType.Value.GetField("WorkAreas", any)!.SetValue(null, (Func<int[][]>)(() => [display ?? Unseen]));
        return RecoveryType.Value.GetMethod("RestoreWindows", any)!;
    }

    /// <summary>A window of the test on a thread of its own, which can be made to stop answering.</summary>
    private sealed class OwnThreadWindow : IDisposable
    {
        private readonly Thread _thread;
        private readonly ManualResetEventSlim _release = new();
        private Dispatcher _dispatcher = null!;
        private HwndSource _source = null!;
        internal nint Handle { get; private set; }

        internal OwnThreadWindow(bool shownFarOff = false)
        {
            using var ready = new ManualResetEventSlim();
            _thread = new Thread(() =>
            {
                SetThreadDpiAwarenessContext(-4);
                _source = new HwndSource(new HwndSourceParameters("stuck test")
                {
                    WindowStyle = shownFarOff ? 0x10CF0000 : 0x00CF0000, ExtendedWindowStyle = 0x08000080 /* no activate, tool window */,
                    PositionX = -6000, PositionY = -6000, Width = 640, Height = 480
                });
                (Handle, _dispatcher) = (_source.Handle, Dispatcher.CurrentDispatcher);
                ready.Set();
                Dispatcher.Run();
            }) { IsBackground = true };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            ready.Wait();
            // A first move takes a new window long by itself (more than the mover waits), so it has had one before the test.
            _dispatcher.Invoke(() =>
            {
                SetWindowPos(Handle, 0, -6001, -6000, 640, 480, 0x0014);
                SetWindowPos(Handle, 0, -6000, -6000, 640, 480, 0x0014);
            }, DispatcherPriority.ApplicationIdle);
        }

        /// <summary>The window answers what is asked, but does not let itself be moved or sized.</summary>
        internal void RefuseMoves() => _dispatcher.Invoke(() => _source.AddHook((nint window, int message, nint w, nint l, ref bool handled) =>
        {
            var flags = 2 * IntPtr.Size + 4 * sizeof(int); // WINDOWPOS.flags
            if (message == 0x46 /* WM_WINDOWPOSCHANGING */) Marshal.WriteInt32(l, flags, Marshal.ReadInt32(l, flags) | 0x3 /* NOSIZE, NOMOVE */);
            return 0;
        }));

        /// <summary>
        /// On its next move the window takes a moment and then picks another size, as a program does on a display with another scale.
        /// </summary>
        internal void ResizeItselfOnTheNextMove(int width, int height) => _dispatcher.Invoke(() =>
        {
            var done = false;
            _source.AddHook((nint window, int message, nint w, nint l, ref bool handled) =>
            {
                if (message == 0x47 /* WM_WINDOWPOSCHANGED */ && !done)
                {
                    done = true;
                    Thread.Sleep(50);
                    SetWindowPos(window, 0, 0, 0, width, height, 0x0016 /* no move, z order or activation */);
                }
                return 0;
            });
        });

        /// <summary>Stops answering, for four seconds at most.</summary>
        internal void Stick()
        {
            var stuck = new ManualResetEventSlim();
            _dispatcher.BeginInvoke(() =>
            {
                stuck.Set();
                // Sleep: a managed wait on this kind of thread would still take what is sent to the window.
                for (var watch = Stopwatch.StartNew(); !_release.IsSet && watch.ElapsedMilliseconds < 4000;) Thread.Sleep(5);
            });
            stuck.Wait();
        }

        /// <summary>Answers again, and has done what was posted to it in the meantime.</summary>
        internal void Unstick()
        {
            _release.Set();
            _dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }

        public void Dispose()
        {
            _release.Set();
            _dispatcher.Invoke(_source.Dispose);
            _dispatcher.InvokeShutdown();
            _thread.Join();
        }
    }

    private static long Milliseconds(Action call)
    {
        var watch = Stopwatch.StartNew();
        call();
        return watch.ElapsedMilliseconds;
    }

    [Fact]
    public void AWindowOfAnotherThreadIsWhereItWasPutWhenTheCallReturns()
    {
        using var other = new OwnThreadWindow();
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            var windows = new NativeWindows();
            for (var step = 0; step < 20; step++)
            {
                var bounds = new Int32Rect(-6000 + step, -6000, 500, 400);
                Assert.True(windows.SetBounds(other.Handle, bounds));
                Assert.Equal(bounds, windows.Rects(other.Handle)!.Value.Bounds);
            }
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }

    /// <summary>What the slide back asks: less patience for the answer, and a move nobody waits for.</summary>
    [Fact]
    public void AStuckProgramCostsASlideBackNoWaiting()
    {
        using var other = new OwnThreadWindow();
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            IWindowSystem windows = new NativeWindows();
            other.Stick();
            var traits = WindowTraits.None;
            Assert.InRange(Milliseconds(() => traits = windows.Traits(other.Handle, 40)), 0, 120);
            Assert.True(traits.HasFlag(WindowTraits.Hung));
            Assert.InRange(Milliseconds(() => traits = windows.Traits(other.Handle, 0)), 0, 30);
            Assert.False(traits.HasFlag(WindowTraits.Hung)); // Windows itself says so after five seconds only
            var posted = false;
            Assert.InRange(Milliseconds(() => posted = windows.Post(other.Handle, new(-5000, -5000, 500, 400))), 0, 30);
            Assert.True(posted);
            other.Unstick();
            Assert.Equal(new Int32Rect(-5000, -5000, 500, 400), windows.Rects(other.Handle)!.Value.Bounds);
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }

    [Fact]
    public void AMoveIsOverWhenTheProgramIsDoneWithIt()
    {
        using var other = new OwnThreadWindow();
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            var windows = new NativeWindows();
            other.ResizeItselfOnTheNextMove(420, 320);
            Assert.True(windows.SetBounds(other.Handle, new(-5000, -5000, 500, 400)));
            Assert.Equal(new Int32Rect(-5000, -5000, 420, 320), windows.Rects(other.Handle)!.Value.Bounds);
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }

    [Fact]
    public void AMoveTheProgramDoesNotTakeIsNotCalledDone()
    {
        using var other = new OwnThreadWindow();
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            var windows = new NativeWindows();
            other.RefuseMoves();
            var taken = true;
            Assert.InRange(Milliseconds(() => taken = windows.SetBounds(other.Handle, new(-5000, -5000, 500, 400))), 0, 800);
            Assert.False(taken);
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }

    [Fact]
    public void AProgramThatStopsAnsweringIsNotWaitedFor()
    {
        using var other = new OwnThreadWindow();
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            var windows = new NativeWindows();
            var window = other.Handle;
            var place = windows.Place(window)!;
            var moved = new Int32Rect(-5000, -5000, 500, 400);
            other.Stick();

            var traits = WindowTraits.None;
            Assert.InRange(Milliseconds(() => traits = windows.Traits(window)), 0, 800);
            Assert.True(traits.HasFlag(WindowTraits.Hung));
            var taken = true;
            Assert.InRange(Milliseconds(() => taken = windows.SetBounds(window, moved)), 0, 800);
            Assert.False(taken);
            Assert.InRange(Milliseconds(() => windows.Unmaximize(window)), 0, 800);
            Assert.InRange(Milliseconds(() => windows.PutBack(window, place with { Bounds = moved with { X = -5500 } })), 0, 800);
            Assert.InRange(Milliseconds(() => windows.Activate(window)), 0, 800);

            other.Unstick(); // what was asked in the meantime happens now
            SpinWait.SpinUntil(() => windows.Rects(window)?.Bounds == moved with { X = -5500 }, 5000);
            Assert.Equal(moved with { X = -5500 }, windows.Rects(window)!.Value.Bounds);
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }

    [Theory]
    [InlineData(0x10CF0000, false)] // overlapped with a title bar, as large as the display: a moved or maximized window
    [InlineData(0x17C00000, false)]
    [InlineData(unchecked((int)0x90000000), true)] // a popup without one: a game, a video, F11
    [InlineData(0x10040000, true)] // only the resize border left
    public void AWindowWithATitleBarIsNotFullScreenHoweverLargeItIs(int style, bool fullScreen) =>
        Assert.Equal(fullScreen, NativeWindows.IsFullScreen(style, () => true));

    [Fact]
    public void RecoveryBringsAPlaceOnNoDisplayOntoOne() => RecoveryOnAWindow((windows, window, journal) =>
    {
        // Saved on a display that is gone now.
        File.WriteAllText(journal, Line(windows, window, "20000 20000 640 480 20000 20000 640 480"));
        Recovery().Invoke(null, [journal]);
        Assert.Equal(new Int32Rect(-5320, -5740, 640, 480), windows.Rects(window)!.Value.Bounds); // the middle of the display
        Assert.False(File.Exists(journal));
    });

    /// <summary>Release review finding 7. Each of these would move the window if its numbers were taken as they stand.</summary>
    [Theory]
    [InlineData("0 4294962296 -5000 640 480 -5000 -5000 640 480")]           // a number that wraps into range
    [InlineData("0 -9223372036854775808 -5000 640 480 -5000 -5000 640 480")]
    [InlineData("0 -5000 -5000 640 480 -5000 -5000 4294967936 480")]
    [InlineData("2 -5000 -5000 640 480 -5000 -5000 640 480")]                // no such flag
    [InlineData("0 -5000 -5000 0 480 -5000 -5000 640 480")]                  // no window has no width
    [InlineData("0 -5000 -5000 640 480 -5000 -5000 -640 480")]
    [InlineData("0 -5000 -5000 640 480 2147483000 -5000 2000 480")]          // a right edge past the numbers Windows has
    public void RecoveryRefusesAPlaceRecordThatCannotBeTrue(string record) => RecoveryOnAWindow((windows, window, journal) =>
    {
        var here = windows.Rects(window)!.Value.Bounds;
        File.WriteAllText(journal, $"{window} {windows.Identify(window)!.Value.Started} 4 2 {record}");
        Recovery().Invoke(null, [journal]);
        Assert.Equal(here, windows.Rects(window)!.Value.Bounds);
        Assert.False(File.Exists(journal));
    });

    /// <summary>Second check: the movers and the last of them. A wrong last mover of a tiled window would skip the tiling guard.</summary>
    [Theory]
    [InlineData("4 0")]   // the last mover is none of the movers
    [InlineData("4 7")]   // no such mover
    [InlineData("4 -1")]
    [InlineData("0 2")]   // nobody moved it
    [InlineData("132 2")] // a mover that does not exist
    public void RecoveryRefusesARecordWhoseMoversCannotBeTrue(string movers) => RecoveryOnAWindow((windows, window, journal) =>
    {
        var here = windows.Rects(window)!.Value.Bounds;
        File.WriteAllText(journal, $"{window} {windows.Identify(window)!.Value.Started} {movers} 0 -5000 -5000 640 480 -5000 -5000 640 480");
        Recovery().Invoke(null, [journal]);
        Assert.Equal(here, windows.Rects(window)!.Value.Bounds);
        Assert.False(File.Exists(journal));
    });

    [Fact]
    public void RecoveryDoesNotTakeAFailedLookUpForAStartTime() => RecoveryOnAWindow((windows, window, journal) =>
    {
        const BindingFlags any = BindingFlags.Static | BindingFlags.NonPublic;
        var restore = Recovery();
        var start = RecoveryType.Value.GetField("StartOf", any)!;
        var real = start.GetValue(null);
        var here = windows.Rects(window)!.Value.Bounds;
        try
        {
            start.SetValue(null, (Func<nint, long>)(_ => 0)); // the look-up fails
            File.WriteAllText(journal, $"{window} 0 4 2 0 -5000 -5000 640 480 -5000 -5000 640 480");
            restore.Invoke(null, [journal]);
        }
        finally { start.SetValue(null, real); }
        Assert.Equal(here, windows.Rects(window)!.Value.Bounds);
        Assert.False(File.Exists(journal));
    });

    [Fact]
    public void RecoveryLeavesAWindowThePersonChangedSince() => RecoveryOnAWindow((windows, window, journal) =>
    {
        var here = windows.Rects(window)!.Value.Bounds;
        File.WriteAllText(journal, Line(windows, window, "-5000 -5000 640 480 -5000 -5000 640 480 -4000 -4000 500 400 -4000 -4000 500 400"));
        Recovery().Invoke(null, [journal]);
        Assert.Equal(here, windows.Rects(window)!.Value.Bounds);
        Assert.False(File.Exists(journal));

        // Still where the mover left it: it goes back.
        var left = $"{here.X} {here.Y} {here.Width} {here.Height}";
        File.WriteAllText(journal, Line(windows, window, $"-5000 -5000 640 480 -5000 -5000 640 480 {left} {left}"));
        Recovery().Invoke(null, [journal]);
        Assert.Equal(new Int32Rect(-5000, -5000, 640, 480), windows.Rects(window)!.Value.Bounds);
    });

    [Fact]
    public void RecoveryDoesNotWaitForProgramsThatStoppedAnswering()
    {
        using var other = new OwnThreadWindow(shownFarOff: true);
        var journal = Path.Combine(Path.GetTempPath(), "dh-stuck-" + Guid.NewGuid().ToString("N"));
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            var line = Line(new NativeWindows(), other.Handle, "-5000 -5000 640 480 -5000 -5000 640 480");
            File.WriteAllLines(journal, Enumerable.Repeat(line, 15));
            var restore = Recovery();
            other.Stick();

            Assert.InRange(Milliseconds(() => restore.Invoke(null, [journal])), 0, 2500);

            Assert.Equal(Enumerable.Repeat(line, 15), File.ReadAllLines(journal)); // all kept for the next time
        }
        finally
        {
            SetThreadDpiAwarenessContext(previous);
            File.Delete(journal);
        }
    }

    /// <summary>Release review finding 2: Windows takes the call, the program does not take the move.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReturnIsDoneWithOnlyWhenTheWindowShowsIt(bool recovery)
    {
        using var other = new OwnThreadWindow(shownFarOff: true);
        var folder = Path.Combine(Path.GetTempPath(), "dh-return-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var journal = Path.Combine(folder, WindowMover.JournalName);
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            var windows = new NativeWindows();
            var line = Line(windows, other.Handle, "-5000 -5000 640 480 -5000 -5000 640 480");
            File.WriteAllLines(journal, [line]);
            var restore = Recovery();
            void PutBack()
            {
                if (recovery) restore.Invoke(null, [journal]);
                else new WindowMover(new OffScreenWindows(windows), journal).PutBackAll();
            }

            other.RefuseMoves();
            PutBack();
            Assert.True(File.Exists(journal));
            Assert.StartsWith(line, Assert.Single(File.ReadAllLines(journal)));
        }
        finally
        {
            SetThreadDpiAwarenessContext(previous);
            Directory.Delete(folder, true);
        }
    }

    /// <summary>Recovery waits a short time for a program that is a moment late.</summary>
    [Fact]
    public void RecoveryDropsTheLineOfAWindowThatTakesTheReturn()
    {
        using var other = new OwnThreadWindow(shownFarOff: true);
        var journal = Path.Combine(Path.GetTempPath(), "dh-taken-" + Guid.NewGuid().ToString("N"));
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            var windows = new NativeWindows();
            File.WriteAllLines(journal, [Line(windows, other.Handle, "-5000 -5000 640 480 -5000 -5000 640 480")]);

            Recovery().Invoke(null, [journal]);

            Assert.False(File.Exists(journal));
            Assert.Equal(new Int32Rect(-5000, -5000, 640, 480), windows.Rects(other.Handle)!.Value.Bounds);
        }
        finally
        {
            SetThreadDpiAwarenessContext(previous);
            File.Delete(journal);
        }
    }

    // ---- The restore rectangle ----

    [Fact]
    public void ARestoreRectangleStaysOnItsSpotWhenTheBarAboveItGoes()
    {
        var display = new Int32Rect(1920, 0, 1920, 1080);
        var barred = new Int32Rect(1980, 40, 1860, 1040); // a strip on the left and on the top edge
        var saved = NativeWindows.BetweenScreenAndWorkspace(new(2000, 60, 800, 600), display, barred, toScreen: true);
        Assert.Equal(new Int32Rect(2060, 100, 800, 600), saved);
        // The bar is still there, or gone: Windows is asked for the same spot on the screen.
        Assert.Equal(new Int32Rect(2000, 60, 800, 600), NativeWindows.BetweenScreenAndWorkspace(saved, display, barred, toScreen: false));
        Assert.Equal(saved, NativeWindows.BetweenScreenAndWorkspace(saved, display, display, toScreen: false));
    }

    [Fact]
    public void AMinimizedWindowsRestoreRectangleIsInScreenPixels() => OnAnUnseenWindow((windows, window) =>
    {
        var shown = windows.Rects(window.Handle)!.Value.Bounds;
        Assert.Equal(shown, windows.Place(window.Handle)!.Normal);
        window.Minimize();
        var place = windows.Place(window.Handle)!;
        Assert.Equal(shown, place.Normal);

        var moved = shown with { X = shown.X + 30, Y = shown.Y + 20 };
        Assert.True(windows.PutBack(window.Handle, place with { Normal = moved }));
        window.Restore();
        Assert.Equal(moved, windows.Rects(window.Handle)!.Value.Bounds);
    });

    /// <summary>Recovery is told of a bar 40 pixels high above the work area, whatever this PC has.</summary>
    [Fact]
    public void RecoveryCountsTheRestoreRectangleFromTheWorkArea() => OnAnUnseenWindow((windows, window) =>
    {
        var journal = Path.Combine(Path.GetTempPath(), "dh-strip-" + Guid.NewGuid().ToString("N"));
        var restore = Recovery();
        var offset = RecoveryType.Value.GetField("WorkOffset", BindingFlags.Static | BindingFlags.NonPublic)!;
        var real = offset.GetValue(null);
        try
        {
            offset.SetValue(null, (Func<int, int, int, int, int[]>)((_, _, _, _) => [0, 40]));
            window.Minimize();
            var raw = RestoreRectangle(window.Handle); // as Windows gives it
            // The dock journals screen pixels: where it left the window, and the old place 50 to the right and 60 further down.
            var left = $"{raw.X} {raw.Y + 40} {raw.Width} {raw.Height}";
            var old = $"{raw.X + 50} {raw.Y + 100} {raw.Width} {raw.Height}";
            File.WriteAllText(journal, Line(windows, window.Handle, $"{old} {old} {left} {left}"));

            restore.Invoke(null, [journal]);

            Assert.False(File.Exists(journal));
            Assert.Equal(raw with { X = raw.X + 50, Y = raw.Y + 60 }, RestoreRectangle(window.Handle));
        }
        finally
        {
            offset.SetValue(null, real);
            File.Delete(journal);
        }
    });

    /// <summary>As in the dock: tiled, then maximized, then minimized by the person still gets the old restore rectangle.</summary>
    [Fact]
    public void RecoveryGivesAMinimizedMaximizedTileItsOldRestorePlace() => OnAnUnseenWindow((windows, window) =>
    {
        var journal = Path.Combine(Path.GetTempPath(), "dh-maxtile-" + Guid.NewGuid().ToString("N"));
        var restore = Recovery();
        try
        {
            var tile = windows.Rects(window.Handle)!.Value.Bounds;
            var old = tile with { X = tile.X + 30, Y = tile.Y + 20 };
            window.Minimize();
            // Minimized from maximized, without maximizing it: that would take the focus.
            Assert.True(windows.PutBack(window.Handle, windows.Place(window.Handle)! with { Maximized = true }));
            Assert.True(windows.Place(window.Handle)!.Maximized);
            static string At(Int32Rect r) => $"{r.X} {r.Y} {r.Width} {r.Height}";
            File.WriteAllText(journal, Line(windows, window.Handle, $"{At(old)} {At(old)} {At(tile)} {At(tile)}"));

            restore.Invoke(null, [journal]);

            var now = windows.Place(window.Handle)!;
            Assert.True(now.Maximized);
            Assert.Equal(old, now.Normal);
            Assert.False(File.Exists(journal));
        }
        finally { File.Delete(journal); }
    });

    private static void OnAnUnseenWindow(Action<NativeWindows, UnseenWindow> test) => Sta.Run(() =>
    {
        var previous = SetThreadDpiAwarenessContext(-4); // real pixels, as in the dock
        try
        {
            using var window = new UnseenWindow();
            test(new NativeWindows(), window);
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    });

    private static Int32Rect RestoreRectangle(nint window)
    {
        var placement = new int[11]; // WINDOWPLACEMENT: the last four are the restore rectangle
        placement[0] = 44;
        Assert.True(GetWindowPlacement(window, placement));
        return new(placement[7], placement[8], placement[9] - placement[7], placement[10] - placement[8]);
    }

    [Fact]
    public void RecoveryReadsTheSameDisplaysAsTheDock() => Sta.Run(() =>
    {
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            var read = (int[][])RecoveryType.Value.GetMethod("ReadWorkAreas", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!;
            var displays = new NativeWindows().Screens();
            Assert.Equal(displays.Select(d => (d.Work.X, d.Work.Y, d.Work.X + d.Work.Width, d.Work.Y + d.Work.Height)).Order(),
                read.Select(a => (a[0], a[1], a[2], a[3])).Order());
            Assert.Equal((displays[0].Work.X, displays[0].Work.Y), (read[0][0], read[0][1])); // the primary one first
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    });

    private static void RecoveryOnAWindow(Action<NativeWindows, nint, string> test) => Sta.Run(() =>
    {
        var journal = Path.Combine(Path.GetTempPath(), "dh-journal-" + Guid.NewGuid().ToString("N"));
        var previous = SetThreadDpiAwarenessContext(-4); // real pixels, as in the dock
        try
        {
            using var source = new HwndSource(new HwndSourceParameters("recovery test")
            {
                WindowStyle = 0x10CF0000 /* overlapped, visible */, ExtendedWindowStyle = 0x08000080 /* no activate, tool window */,
                PositionX = -6000, PositionY = -6000, Width = 640, Height = 480
            });
            test(new NativeWindows(), source.Handle, journal);
        }
        finally
        {
            SetThreadDpiAwarenessContext(previous);
            File.Delete(journal);
        }
    });

    private static string Line(NativeWindows windows, nint window, string places) =>
        $"{window} {windows.Identify(window)!.Value.Started} 4 2 0 {places}";

    /// <summary>The real calls, without the two things that are true of a test window: it is ours, and it is far off the screen.</summary>
    private sealed class OffScreenWindows(NativeWindows real) : IWindowSystem
    {
        public WindowId? Identify(nint window) => real.Identify(window);
        public WindowTraits Traits(nint window) => real.Traits(window) & ~(WindowTraits.Own | WindowTraits.Elevated | WindowTraits.Parked);
        public (Int32Rect Bounds, Int32Rect Frame)? Rects(nint window) =>
            real.Rects(window) is { } rects ? (rects.Bounds, rects.Bounds) : null;
        public WindowPlace? Place(nint window) => real.Place(window);
        public void Unmaximize(nint window) => real.Unmaximize(window);
        public bool SetBounds(nint window, Int32Rect bounds) => real.SetBounds(window, bounds);
        public bool PutBack(nint window, WindowPlace place) => real.PutBack(window, place);
        public Display[] Screens() => [new(1, "off", new(-7000, -7000, 4000, 3000), true)];
        public nint Foreground() => 0;
        public void Activate(nint window) { }
    }

    private static Assembly CompileRecovery(string folder)
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        var library = Path.Combine(folder, "recovery.dll");
        var compiler = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
        using var run = Process.Start(new ProcessStartInfo(compiler,
            $"/nologo /warnaserror /target:library /reference:System.Windows.Forms.dll \"/out:{library}\" \"{Path.Combine(root!, "Recovery", "Recovery.cs")}\"")
            { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var output = run.StandardOutput.ReadToEnd();
        run.WaitForExit();
        Assert.True(run.ExitCode == 0, output);
        return Assembly.LoadFrom(library);
    }

    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(nint window, [In, Out] int[] placement);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
