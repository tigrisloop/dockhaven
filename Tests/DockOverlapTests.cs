using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>Issue 7: which window decides whether the dock stands aside. No window is shown by these tests.</summary>
[Collection("UiText")]
public class DockOverlapTests
{
    private const int Topmost = 0x8, Transparent = 0x20, Tool = 0x80, App = 0x40000, NeverActivates = 0x08000000;

    // The dock stands at the bottom of a 1920 x 1080 display.
    private static readonly Int32Rect Place = new(460, 1000, 1000, 80);
    private static readonly Int32Rect Whole = new(0, 0, 1920, 1080), Clear = new(100, 100, 600, 400), OnTheDock = new(800, 900, 300, 150);

    private static DockOverlap.Facts Window(nint window, Int32Rect bounds, bool here = true, bool maximized = false, int style = 0,
        bool owned = false, bool own = false, string kind = "SomeApp") => new(window, kind, own, here, style, owned, maximized, bounds);

    private static readonly DockOverlap.Facts Maximized = Window(9, Whole, maximized: true);
    private static readonly DockOverlap.Facts Desktop = Window(99, Whole, kind: "Progman");

    [Fact]
    public void AClickOnAnotherDisplayLeavesTheMaximizedWindowBehindTheDock()
    {
        var clicked = Window(1, new(2000, 100, 800, 600), here: false);
        Assert.Equal((true, (nint)9), DockOverlap.Find([clicked, Maximized, Desktop], Place));
    }

    [Fact]
    public void OnlyTheTopAppWindowOfTheDocksDisplayIsTested()
    {
        Assert.Equal((false, (nint)1), DockOverlap.Find([Window(1, Clear), Maximized, Desktop], Place));
        Assert.Equal((true, (nint)2), DockOverlap.Find([Window(2, OnTheDock), Window(1, Clear)], Place));
        Assert.Equal((false, (nint)0), DockOverlap.Find([Desktop], Place));
        Assert.Equal((false, (nint)0), DockOverlap.Find([], Place));
    }

    [Theory]
    [InlineData(Topmost, false)] // an overlay or a picture-in-picture window
    [InlineData(Tool, false)]    // a palette or a helper
    [InlineData(0, true)]        // a dialog of the window below it
    public void WhatIsNoAppWindowDoesNotEndTheSearch(int style, bool owned)
    {
        Assert.Equal((true, (nint)9), DockOverlap.Find([Window(1, Clear, style: style, owned: owned), Maximized], Place));
        Assert.Equal((false, (nint)2), DockOverlap.Find([Window(1, Clear, style: style, owned: owned), Window(2, Clear)], Place));
    }

    [Theory]
    [InlineData(Topmost, false)]
    [InlineData(Tool, false)]
    [InlineData(0, true)]
    public void ButItCountsWhenItCoversTheDocksPlace(int style, bool owned) =>
        Assert.Equal((true, (nint)1), DockOverlap.Find([Window(1, OnTheDock, style: style, owned: owned), Window(2, Clear)], Place));

    [Fact]
    public void AToolOrOwnedWindowThatAsksForATaskbarButtonIsAnApp()
    {
        Assert.Equal((false, (nint)1), DockOverlap.Find([Window(1, Clear, style: Tool | App), Maximized], Place));
        Assert.Equal((false, (nint)1), DockOverlap.Find([Window(1, Clear, style: App, owned: true), Maximized], Place));
    }

    [Theory]
    [InlineData("Shell_TrayWnd", Topmost)]
    [InlineData("Shell_SecondaryTrayWnd", Topmost)]
    [InlineData("Overlay", Topmost | Transparent)]      // drawn over the screen, clicks go through
    [InlineData("Keyboard", Topmost | NeverActivates)]  // could never be the window in front, so it never counted
    public void TheShellAndOverlaysAreNotSeen(string kind, int style)
    {
        var above = Window(1, Whole, style: style, kind: kind);
        Assert.Equal((false, (nint)2), DockOverlap.Find([above, Window(2, Clear)], Place));
        Assert.Equal((true, (nint)9), DockOverlap.Find([above, Maximized], Place));
    }

    // Win+D raises the desktop above the windows it cannot minimize; Progman spans all displays, so it may count to another one.
    [Theory]
    [InlineData("Progman", true)]
    [InlineData("Progman", false)]
    [InlineData("WorkerW", true)]
    public void TheDesktopOnTopHidesWhatIsBelowIt(string kind, bool here)
    {
        Assert.Equal((false, (nint)0), DockOverlap.Find([Window(1, Whole, here: here, kind: kind), Maximized], Place));
        Assert.Equal((true, (nint)9), DockOverlap.Find([Window(1, new(-1920, 0, 1920, 1080), here: false, kind: kind), Maximized], Place));
    }

    [Fact]
    public void DockhavensOwnWindowsAndEmptyOnesAreNotSeen()
    {
        Assert.Equal((false, (nint)2), DockOverlap.Find([Window(1, Whole, maximized: true, own: true), Window(2, Clear)], Place));
        Assert.Equal((true, (nint)9), DockOverlap.Find([Window(1, new(900, 1040, 0, 0)), Maximized], Place));
    }

    [Fact]
    public void AWindowOfAnotherDisplayNeverCounts() =>
        Assert.Equal((false, (nint)0), DockOverlap.Find([Window(1, OnTheDock, here: false, maximized: true), Desktop], Place));

    [Fact]
    public void NoWindowIsReadAfterTheAnswer()
    {
        static IEnumerable<DockOverlap.Facts> Stack()
        {
            yield return Window(1, Clear);
            Assert.Fail("read on after the top app window");
        }
        Assert.False(DockOverlap.Find(Stack(), Place).Behind);
    }

    // Three displays with mixed scaling: a portrait one at 150% left of the primary one, a 125% one on the right.
    [Theory]
    [InlineData(-1440, 2300, 1440, 260, DockEdge.Bottom, 1.5)]
    [InlineData(1920, 0, 2560, 200, DockEdge.Top, 1.25)]
    [InlineData(-1440, -300, 200, 2560, DockEdge.Left, 1.5)]
    [InlineData(4280, 0, 200, 1440, DockEdge.Right, 1.25)]
    [InlineData(460, 920, 1000, 160, DockEdge.Bottom, 1.0)]
    public void TheDocksPlaceLeavesOutTheRoomForGrownIcons(int x, int y, int width, int height, DockEdge edge, double scale)
    {
        var room = (int)Math.Round(TaskbarReplacementSession.DockHeadroomDips * scale);
        var expected = edge switch
        {
            DockEdge.Top => new Int32Rect(x, y, width, height - room),
            DockEdge.Left => new Int32Rect(x, y, width - room, height),
            DockEdge.Right => new Int32Rect(x + room, y, width - room, height),
            _ => new Int32Rect(x, y + room, width, height - room)
        };
        var place = DockOverlap.DockPlace(new(x, y, width, height), edge, scale);
        Assert.Equal(expected, place);
        // A window that reaches one pixel into that room only stays clear; one pixel further it is behind the dock.
        var reach = edge switch
        {
            DockEdge.Top => new Int32Rect(x, place.Y + place.Height - 1, width, 500),
            DockEdge.Left => new Int32Rect(place.X + place.Width - 1, y, 500, height),
            DockEdge.Right => new Int32Rect(place.X - 499, y, 500, height),
            _ => new Int32Rect(x, place.Y - 499, width, 500)
        };
        Assert.True(DockOverlap.Find([Window(1, reach)], place).Behind);
        var short_ = edge switch
        {
            DockEdge.Top => new Int32Rect(x, place.Y + place.Height, width, 500),
            DockEdge.Left => new Int32Rect(place.X + place.Width, y, 500, height),
            DockEdge.Right => new Int32Rect(place.X - 500, y, 500, height),
            _ => new Int32Rect(x, place.Y - 500, width, 500)
        };
        Assert.False(DockOverlap.Find([Window(1, short_)], place).Behind);
    }

    [Theory]
    [InlineData(WindowEvents.LocationChange)]
    [InlineData(WindowEvents.Hide)]
    [InlineData(WindowEvents.Destroy)]
    [InlineData(WindowEvents.Cloaked)]
    [InlineData(WindowEvents.MinimizeStart)]
    [InlineData(WindowEvents.MinimizeEnd)]
    public void TheTestedWindowOrTheOneInFrontChangingIsAReasonToLookAgain(uint kind)
    {
        Assert.True(DockOverlap.Concerns(new(kind, 5, 0, 0), tested: 5, foreground: 7));
        Assert.True(DockOverlap.Concerns(new(kind, 7, 0, 0), tested: 5, foreground: 7));
        Assert.False(DockOverlap.Concerns(new(kind, 6, 0, 0), tested: 5, foreground: 7));
    }

    [Fact]
    public void ARenameIsNoReason() => Assert.False(DockOverlap.Concerns(new(WindowEvents.NameChange, 5, 0, 0), 5, 5));

    [Fact]
    public void TheControllerListensOnlyWhileTheAnswerIsUsed() => Run((controller, windows) =>
    {
        Assert.Empty(windows.Hooks);
        controller.SetMode(AutoHideMode.Always);
        Assert.Empty(windows.Hooks);
        controller.SetMode(AutoHideMode.Smart);
        Assert.NotEmpty(windows.Hooks);
        controller.SetMode(AutoHideMode.Disabled);
        Assert.Empty(windows.Hooks);
        controller.FollowForGlass = true;
        Assert.NotEmpty(windows.Hooks);
        controller.FollowForGlass = false;
        Assert.Empty(windows.Hooks);
        controller.SetMode(AutoHideMode.Smart);
        controller.Dispose();
        Assert.Empty(windows.Hooks);
    });

    [Fact]
    public void TheTopWindowGoingAwayRunsTheTestAgain() => Run((controller, windows) =>
    {
        var answer = (Behind: false, Window: (nint)5);
        var looks = 0;
        var changes = 0;
        controller.Look = () => { looks++; return answer; };
        controller.WindowBehindChanged += () => changes++;
        controller.SetMode(AutoHideMode.Smart);
        Settle();
        Assert.Equal((1, false), (looks, controller.HasOverlap));

        answer = (true, 9); // the window on top is minimized: the maximized one below it is seen
        windows.Send(WindowEvents.MinimizeStart, 5);
        windows.Send(WindowEvents.LocationChange, 5);
        Settle();
        Assert.Equal((2, true, true, 1), (looks, controller.HasOverlap, controller.WindowBehind, changes)); // one look for both events

        windows.Send(WindowEvents.LocationChange, 6); // some other window
        Settle();
        Assert.Equal(2, looks);

        controller.Asleep = () => true; // hidden or locked
        windows.Send(WindowEvents.Destroy, 9);
        Settle();
        Assert.Equal(2, looks);

        // An app leaves full screen: its events arrive while the dock is still hidden, the look comes after the dock is back.
        var hidden = true;
        controller.Asleep = () => hidden;
        windows.Send(WindowEvents.LocationChange, 9);
        hidden = false;
        Settle();
        Assert.Equal(3, looks);
    });

    [Fact]
    public void AWindowThatIsNotShownIsNotInTheStack() => Sta.Run(() =>
    {
        using var hidden = new HwndSource(new HwndSourceParameters("overlap test") { WindowStyle = 0x00CF0000 /* overlapped, not shown */ });
        Assert.DoesNotContain(DockOverlap.Stack(0), window => window.Window == hidden.Handle);
    });

    /// <summary>Release review finding 10: the dock also asks on every change of the window in front.</summary>
    [Fact]
    public void TheWindowsAreNotWalkedWhenNobodyUsesTheAnswerOrTheDockSleeps() => Run((controller, windows) =>
    {
        var looks = 0;
        controller.Look = () => { looks++; return (false, 0); };
        controller.CheckWindows(); // neither smart hide nor adaptive glass
        controller.SetMode(AutoHideMode.Always);
        controller.CheckWindows();
        Assert.Equal(0, looks);

        controller.FollowForGlass = true;
        controller.Asleep = () => true; // hidden or locked
        controller.CheckWindows();
        Settle();
        Assert.Equal(0, looks);

        controller.Asleep = () => false;
        controller.CheckWindows();
        Assert.Equal(1, looks);
    });

    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Run(Action<DockAutoHideController, FakeHooks> body) => Sta.Run(() =>
    {
        var windows = new FakeHooks();
        using var controller = new DockAutoHideController(new System.Windows.Window(), 0, new TranslateTransform(), new Border(), () => true)
        {
            Events = windows.Events(), Look = () => (false, 0), Foreground = () => 0, Asleep = () => false
        };
        body(controller, windows);
        Dispatcher.CurrentDispatcher.InvokeShutdown();
    });

    private sealed class FakeHooks
    {
        internal readonly Dictionary<nint, (uint First, uint Last, WindowEvents.Callback Callback)> Hooks = [];
        private nint _next;

        internal WindowEvents Events() => new(
            (first, last, callback, _) => { Hooks[++_next] = (first, last, callback); return _next; },
            hook => Hooks.Remove(hook),
            window => window);

        internal void Send(uint kind, nint window)
        {
            foreach (var (hook, set) in Hooks.ToArray())
                if (kind >= set.First && kind <= set.Last) set.Callback(hook, kind, window, 0, 0, 0, 0);
        }
    }
}
