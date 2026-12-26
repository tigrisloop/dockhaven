using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public sealed class WindowSlideBackTargetTests
{
    private const int Caption = 0x00C00000, Sizing = 0x00040000, Popup = unchecked((int)0x80000000), Tool = 0x80, NoActivate = 0x08000000, Child = 0x40000000;

    /// <summary>One display with a 40 px bar (or a dock) at the bottom.</summary>
    private static readonly (Int32Rect Display, Int32Rect Work)[] One = [(new(0, 0, 1920, 1080), new(0, 0, 1920, 1040))];

    /// <summary>A second display to the right, with its bar at the top.</summary>
    private static readonly (Int32Rect Display, Int32Rect Work)[] Two = [One[0], (new(1920, 0, 2560, 1440), new(1920, 60, 2560, 1380))];

    private static SlideFacts Window(int x, int y, int width = 800, int height = 500, int style = Caption | Sizing) =>
        new(WindowTraits.None, style, 0, Snapped: false, new(x, y, width, height));

    private static Int32Rect? Target(SlideFacts window, (Int32Rect, Int32Rect)[]? screens = null) =>
        WindowSlideBack.Target(window, screens ?? One);

    [Theory]
    [InlineData(100, 700, 100, 540)]    // under the bar at the bottom
    [InlineData(-300, 200, 0, 200)]     // off the left edge
    [InlineData(1500, 200, 1120, 200)]  // off the right edge
    [InlineData(100, -80, 100, 0)]      // the title bar above the top
    [InlineData(1700, 900, 1120, 540)]  // off two edges at once
    public void AWindowPartlyOutsideTheWorkAreaGoesBackInside(int x, int y, int toX, int toY) =>
        Assert.Equal(new Int32Rect(toX, toY, 800, 500), Target(Window(x, y)));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1120, 540)]
    [InlineData(400, 300)]
    [InlineData(-2, 542)]   // two pixels of rounding
    public void AWindowInsideStays(int x, int y) => Assert.Null(Target(Window(x, y)));

    [Fact]
    public void ThreePixelsAreOutside() => Assert.Equal(new Int32Rect(0, 0, 800, 500), Target(Window(-3, 0)));

    /// <summary>With auto-hide on nothing is reserved: the work area is the whole display, so only its edges count.</summary>
    [Fact]
    public void WithNothingReservedOnlyTheEdgesOfTheScreenCount()
    {
        (Int32Rect, Int32Rect)[] bare = [(new(0, 0, 1920, 1080), new(0, 0, 1920, 1080))];
        Assert.Null(Target(Window(100, 580), bare));
        Assert.Equal(new Int32Rect(100, 580, 800, 500), Target(Window(100, 700), bare));
    }

    [Fact]
    public void AWindowTooLargeIsMadeToFitWhenItCanBeSized() =>
        Assert.Equal(new Int32Rect(0, 0, 1920, 1040), Target(Window(-20, 30, 2000, 1200)));

    [Fact]
    public void AWindowOfAFixedSizeKeepsItAndShowsItsTopLeft()
    {
        Assert.Equal(new Int32Rect(0, 0, 2000, 1200), Target(Window(100, 30, 2000, 1200, Caption)));
        Assert.Null(Target(Window(0, 0, 2000, 1200, Caption))); // nothing more to do for it
    }

    [Theory]
    [InlineData(nameof(WindowTraits.Hidden))]
    [InlineData(nameof(WindowTraits.Cloaked))]
    [InlineData(nameof(WindowTraits.Minimized))]
    [InlineData(nameof(WindowTraits.Maximized))]
    [InlineData(nameof(WindowTraits.FullScreen))]
    [InlineData(nameof(WindowTraits.Elevated))]
    [InlineData(nameof(WindowTraits.Hung))]
    [InlineData(nameof(WindowTraits.Parked))]
    [InlineData(nameof(WindowTraits.Dragged))]
    [InlineData(nameof(WindowTraits.Own))]
    public void SomeWindowsAreLeftAlone(string trait) =>
        Assert.Null(Target(Window(-300, 200) with { Traits = Enum.Parse<WindowTraits>(trait) }));

    [Fact]
    public void ASnappedWindowIsLeftAlone() => Assert.Null(Target(Window(-300, 200) with { Snapped = true }));

    [Theory]
    [InlineData(Caption, Tool)]          // a tool window
    [InlineData(Caption, NoActivate)]    // never the window in front: an overlay or a notification
    [InlineData(Popup, 0)]               // a menu, a splash screen, a pop-up of its own making
    public void SomethingThatIsNotAnAppWindowIsLeftAlone(int style, int exStyle) =>
        Assert.Null(Target(Window(-300, 200) with { Style = style, ExStyle = exStyle }));

    [Fact]
    public void AWindowInsideAnotherWindowIsLeftAlone() =>
        Assert.Null(Target(Window(-300, 200) with { Style = Caption | Sizing | Child }));

    [Fact]
    public void AWindowThatNoDisplayShowsIsLeftAlone() => Assert.Null(Target(Window(-2000, 200)));

    [Fact]
    public void AWindowOnTwoDisplaysStaysThere() => Assert.Null(Target(Window(1500, 200), Two));

    [Fact]
    public void AnEdgeThatOnlyPokesIntoTheNextDisplayIsSlidBack() =>
        Assert.Equal(new Int32Rect(1120, 200, 800, 500), Target(Window(1150, 200), Two));

    [Fact]
    public void AWindowGoesIntoTheWorkAreaOfItsOwnDisplay() =>
        Assert.Equal(new Int32Rect(2500, 60, 800, 500), Target(Window(2500, 10), Two));
}

/// <summary>What it listens to, when it moves and when it gives up, on made-up windows, events and time.</summary>
public sealed class WindowSlideBackTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dh-slide-" + Guid.NewGuid().ToString("N"));
    private readonly WindowMoverTests.FakeWindows _windows = new();
    private readonly Pc _pc = new();
    private readonly Clock _clock = new();
    private readonly Dictionary<nint, (uint Kind, WindowEvents.Callback Callback)> _hooks = [];
    private readonly WindowMover _mover;
    private readonly WindowSlideBack _slide;
    private nint _nextHook;
    private string Journal => Path.Combine(_folder, "window-places.txt");

    /// <summary>Partly under the bar of the only display, and where it belongs.</summary>
    private static readonly Int32Rect Under = new(100, 700, 800, 500), Inside = new(100, 540, 800, 500);

    public WindowSlideBackTests()
    {
        Directory.CreateDirectory(_folder);
        var events = new WindowEvents((first, _, callback, _) => { _hooks[++_nextHook] = (first, callback); return _nextHook; },
            hook => _hooks.Remove(hook), window => window);
        _mover = new(_windows, Journal, () => _clock.Now);
        _slide = new(_pc, _windows, _mover, events, _clock.Later, () => _clock.Now);
        _windows[1].Bounds = Under;
        _clock.Held = () => _windows.Now; // what the calls waited for the other program
    }

    public void Dispose()
    {
        _slide.Dispose();
        Directory.Delete(_folder, true);
    }

    private sealed class Pc : ISlideBackPc
    {
        internal int Style = 0x00C40000; // a title bar and a sizing border
        internal readonly HashSet<nint> SnappedWindows = [];
        internal readonly List<nint> Visible = [];
        public (int Style, int ExStyle) Styles(nint window) => (Style, 0);
        public bool Snapped(nint window) => SnappedWindows.Contains(window);
        public IReadOnlyList<(Int32Rect Display, Int32Rect Work)> Screens() => [(new(0, 0, 1920, 1080), new(0, 0, 1920, 1040))];
        public IEnumerable<nint> Shown() => Visible;
        internal bool Effect;
        public bool InEffect(nint window) => Effect;
        public bool Busy { get; set; }
        public bool Animate { get; set; } = true;
    }

    /// <summary>One-shot timers that run when the test lets time pass.</summary>
    private sealed class Clock
    {
        internal long Now, LongestHeld;
        internal Func<long> Held = () => 0;
        internal readonly List<Timer> Waiting = [];

        internal sealed class Timer(Clock clock, long due, Action action) : IDisposable
        {
            internal long Due => due;
            internal Action Action => action;
            public void Dispose() => clock.Waiting.Remove(this);
        }

        internal IDisposable Later(TimeSpan delay, Action action)
        {
            var timer = new Timer(this, Now + (long)delay.TotalMilliseconds, action);
            Waiting.Add(timer);
            return timer;
        }

        internal void Run(long milliseconds)
        {
            var end = Now + milliseconds;
            while (Waiting.Where(timer => timer.Due <= end).MinBy(timer => timer.Due) is { } next)
            {
                Waiting.Remove(next);
                Now = next.Due;
                var held = Held();
                next.Action();
                LongestHeld = Math.Max(LongestHeld, Held() - held);
            }
            Now = end;
        }
    }

    private void Send(uint kind, nint window)
    {
        foreach (var (hook, set) in _hooks.ToArray())
            if (set.Kind == kind) set.Callback(hook, kind, window, 0, 0, 0, 0);
    }

    private void Drop(nint window = 1) => Send(WindowEvents.MoveSizeEnd, window);
    private void Show(nint window = 1) => Send(WindowEvents.Show, window);
    private Int32Rect At(nint window = 1) => _windows[window].Bounds;

    [Fact]
    public void WhenItIsOffNothingListensOrWaits()
    {
        Assert.Empty(_hooks);
        _slide.Start();
        _slide.Start();
        Assert.Equal(2, _hooks.Count);
        Assert.Empty(_clock.Waiting);
        Drop();
        _slide.Stop();
        Assert.Empty(_hooks);
        Assert.Empty(_clock.Waiting);
        _clock.Run(5000);
        Assert.Equal(Under, At());
    }

    [Fact]
    public void ADroppedWindowSlidesBackInAboutAFifthOfASecond()
    {
        var seen = new List<(long At, int Y)>();
        _windows[1].BeforeMove = () => seen.Add((_clock.Now, At().Y));
        _slide.Start();
        Drop();
        _clock.Run(5000);

        Assert.Equal(Inside, At());
        Assert.InRange(seen.Count, 5, 20);
        Assert.Equal(seen.Select(step => step.Y).OrderDescending(), seen.Select(step => step.Y)); // one way only
        Assert.InRange(seen[^1].At - seen[0].At, 150, 230);
        Assert.Empty(_clock.Waiting);
    }

    [Fact]
    public void WithAnimationsOffItGoesInOneMove()
    {
        _pc.Animate = false;
        _slide.Start();
        Drop();
        _clock.Run(5000);
        Assert.Equal(Inside, At());
        Assert.Equal(1, _windows[1].Moves);
    }

    [Fact]
    public void ANewWindowSlidesBackOnce()
    {
        _slide.Start();
        Show();
        _clock.Run(5000);
        Assert.Equal(Inside, At());

        _windows[1].Bounds = Under; // the program hid it and shows it again where it likes
        Show();
        _clock.Run(5000);
        Assert.Equal(Under, At());
    }

    [Fact]
    public void WhatWasThereWhenItWasSwitchedOnIsNotNew()
    {
        _pc.Visible.Add(1);
        _slide.Start();
        Show();
        _clock.Run(5000);
        Assert.Equal(0, _windows[1].Moves);
    }

    [Fact]
    public void ADroppedWindowIsNotNewAfterwards()
    {
        _slide.Start();
        _windows[1].Bounds = Inside;
        Drop();
        _clock.Run(5000);
        _windows[1].Bounds = Under; // on another virtual desktop and back, say
        Show();
        _clock.Run(5000);
        Assert.Equal(0, _windows[1].Moves);
    }

    [Fact]
    public void AWindowStillBeingDraggedIsNotFought()
    {
        _slide.Start();
        Show();
        _windows[1].Traits = WindowTraits.Dragged;
        _clock.Run(5000);
        Assert.Equal(0, _windows[1].Moves);
    }

    [Fact]
    public void TakingHoldOfItDuringTheSlideEndsTheSlide()
    {
        _windows[1].BeforeMove = () => _windows[1].Traits = WindowTraits.Dragged;
        _slide.Start();
        Drop();
        _clock.Run(5000);
        Assert.Equal(1, _windows[1].Moves);
        Assert.Empty(_clock.Waiting);
    }

    [Fact]
    public void SnappingItDuringTheSlideEndsTheSlide()
    {
        _slide.Start();
        Drop();
        _clock.Run(150);
        var half = new Int32Rect(0, 0, 960, 1040);
        _windows[1].Bounds = half;
        _pc.SnappedWindows.Add(1);
        var moves = _windows[1].Moves;
        _clock.Run(5000);
        Assert.Equal(half, At());
        Assert.Equal(moves, _windows[1].Moves);
    }

    [Fact]
    public void AWindowAFeatureHoldsIsLeftAlone()
    {
        _mover.Hold(1, MoveSource.Tiling);
        _slide.Start();
        Drop();
        _clock.Run(5000);
        Assert.Equal(0, _windows[1].Moves);
        Assert.Empty(_clock.Waiting);
    }

    [Fact]
    public void NothingMovesWhileTheScreenIsBusy()
    {
        _pc.Busy = true;
        _slide.Start();
        Show();
        _clock.Run(5000);
        _pc.Busy = false;
        Show(); // seen then, so not new now
        _clock.Run(5000);
        Assert.Equal(0, _windows[1].Moves);
    }

    [Fact]
    public void AnAppThatMovesItselfBackIsTriedThreeTimes()
    {
        _pc.Animate = false;
        _slide.Start();
        Drop();
        var slid = 0;
        for (var i = 0; i < 500; i++)
        {
            _clock.Run(10);
            if (At() != Inside) continue;
            slid++;
            _windows[1].Bounds = Under;
        }
        Assert.Equal(3, slid);
        Assert.Empty(_clock.Waiting);

        Drop(); // and then it is left for good
        _clock.Run(5000);
        Assert.Equal(Under, At());
    }

    [Fact]
    public void AnAppThatMovesItselfDuringTheSlideIsTriedThreeTimesToo()
    {
        _slide.Start();
        Drop();
        for (var i = 0; i < 1000; i++)
        {
            _clock.Run(10);
            if (At() != Under) _windows[1].Bounds = Under;
        }
        Assert.Equal(3, _windows[1].Moves);
        Assert.Empty(_clock.Waiting);
    }

    [Theory]
    [InlineData(10)]    // answers at once
    [InlineData(180)]   // just inside the 200 ms of a ping
    [InlineData(1000)]  // does not answer in time
    public void ASlowProgramNeverHoldsTheInterfaceThreadForLong(int answersAfter)
    {
        _windows[1].AnswersAfter = answersAfter;
        _windows[1].Lands = move => _clock.Later(TimeSpan.FromMilliseconds(200), move);
        _slide.Start();
        Drop();
        _clock.Run(10_000);
        Assert.InRange(_clock.LongestHeld, 0, 50);
        Assert.Empty(_clock.Waiting);
    }

    [Fact]
    public void AProgramSlowToTakeItsMovesIsSlidBackOneStepAtATime()
    {
        var pending = 0;
        var most = 0;
        _windows[1].Lands = move =>
        {
            most = Math.Max(most, ++pending);
            _clock.Later(TimeSpan.FromMilliseconds(200), () => { pending--; move(); });
        };
        _slide.Start();
        Drop();
        _clock.Run(10_000);
        Assert.Equal(Inside, At());
        Assert.Equal(1, most); // no queue of moves builds up in the program
        Assert.Empty(_clock.Waiting);
    }

    [Fact]
    public void AWindowThatRefusesTheMoveIsTriedThreeTimesAndHoldsNothing()
    {
        _windows[1].Refuses = true;
        _slide.Start();
        Drop();
        _clock.Run(20_000);
        Assert.Equal(3, _windows[1].Moves);
        Assert.InRange(_clock.LongestHeld, 0, 50);
        Assert.Empty(_clock.Waiting);
    }

    [Theory]
    [InlineData(nameof(WindowTraits.Hung))]
    [InlineData(nameof(WindowTraits.Cloaked))]
    public void ANewWindowStillLoadingIsLookedAtAgain(string trait)
    {
        _windows[1].Traits = Enum.Parse<WindowTraits>(trait);
        _slide.Start();
        Show();
        _clock.Run(1000);
        Assert.Equal(0, _windows[1].Moves);
        _windows[1].Traits = WindowTraits.None;
        _clock.Run(5000);
        Assert.Equal(Inside, At());
        Assert.Empty(_clock.Waiting);
    }

    [Fact]
    public void AfterThreeLaterLooksItIsLeft()
    {
        _windows[1].Traits = WindowTraits.Cloaked; // on another virtual desktop
        _slide.Start();
        Show();
        _clock.Run(3700); // 250, then 500, 1000 and 2000
        Assert.Single(_clock.Waiting);
        _clock.Run(100);
        Assert.Empty(_clock.Waiting);
        Assert.Equal(0, _windows[1].Moves);
    }

    [Fact]
    public void AWindowLeftAloneForMoreThanThatIsNotLookedAtAgain()
    {
        _windows[1].Traits = WindowTraits.Cloaked | WindowTraits.Minimized;
        _slide.Start();
        Show();
        _clock.Run(300);
        Assert.Empty(_clock.Waiting);
    }

    [Fact]
    public void TakingHoldOfItBeforeItHasMovedEndsTheSlide()
    {
        _windows[1].BeforeMove = () => _pc.Busy = true; // the button is down on the title bar, no move loop yet
        _slide.Start();
        Drop();
        _clock.Run(5000);
        Assert.Equal(1, _windows[1].Moves);
        Assert.Empty(_clock.Waiting);
    }

    [Fact]
    public void AWindowTheOpenEffectHoldsSlidesBackWhenItShowsIt()
    {
        _pc.Effect = true;
        _slide.Start();
        Show();
        _clock.Run(1500);
        Assert.Equal(0, _windows[1].Moves);
        _pc.Effect = false;
        _clock.Run(5000);
        Assert.Equal(Inside, At());
        Assert.Empty(_clock.Waiting);
    }

    [Fact]
    public void ASlidWindowIsNotPutBackUnderTheDock()
    {
        _slide.Start();
        Drop();
        _clock.Run(5000);
        Assert.False(File.Exists(Journal));
        _mover.PutBackAll();
        Assert.Equal(Inside, At());
    }

    [Fact]
    public void AWindowTheUserDroppedAfterAnotherFeatureMovedItStays()
    {
        _mover.Move(1, new(0, 0, 960, 1040), MoveSource.Tiling);
        _windows[1].Bounds = Under; // the person drags it half off the screen
        _slide.Start();
        Drop();
        _clock.Run(5000);
        _mover.PutBack(MoveSource.Tiling); // tiling switched off
        Assert.Equal(Inside, At());
    }
}

public sealed class SlideBackPcTests
{
    /// <summary>The real calls, which only read, on a window of the test that is never shown.</summary>
    [Fact]
    public void WindowsAnswersWhatIsAsked() => Sta.Run(() =>
    {
        using (var own = new HwndSource(new HwndSourceParameters("slide back test") { WindowStyle = 0x00CF0000 /* overlapped, not shown */ }))
        {
            var pc = new SlideBackPc();
            Assert.True(WindowSlideBack.AppWindow(pc.Styles(own.Handle).Style, pc.Styles(own.Handle).ExStyle));
            Assert.False(pc.Snapped(own.Handle));
            Assert.False(pc.InEffect(own.Handle));
            Assert.DoesNotContain(own.Handle, pc.Shown()); // never shown
            var screens = pc.Screens();
            Assert.NotEmpty(screens);
            Assert.All(screens, screen => Assert.True(screen.Work.Width > 0 && screen.Work.Width <= screen.Display.Width));
        }
        Dispatcher.CurrentDispatcher.InvokeShutdown();
    });
}

public sealed class SlideBackEffectTests
{
    /// <summary>
    /// The question to the open effect, on a window of the test that is never shown. A window of Windows' own kind: WPF's
    /// takes the see-through style off again.
    /// </summary>
    [Fact]
    public void TheWindowTheEffectHasMadeInvisibleIsKnown() => Sta.Run(() =>
    {
        var own = CreateWindowEx(0x08000080 /* never activates, tool window */, "STATIC", "effect test", 0x00CF0000, 0, 0, 100, 100, 0, 0, 0, 0);
        try
        {
            using var genie = new GenieAnimator();
            var pc = new SlideBackPc();
            object[] hide = [own, 0];
            Assert.True((bool)typeof(GenieAnimator).GetMethod("TryHide", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(genie, hide)!);
            Assert.True(pc.InEffect(own));
            genie.Dispose(); // gives the window back
            Assert.False(pc.InEffect(own));
        }
        finally { DestroyWindow(own); }
    });

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(int exStyle, string kind, string name, int style, int x, int y, int width, int height,
        nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
}

public sealed class SlideBackRecordTests
{
    [Fact]
    public void TheSwitchIsOffAtFirstAndSurvivesSaving()
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-slide-");
        try
        {
            var store = new DockSettingsStore(Path.Combine(folder.FullName, "settings.json"));
            Assert.NotEqual(true, store.Load().Settings.SlideBack?.Enabled);
            Assert.Null(store.Save(store.Load().Settings with { SlideBack = new() { Enabled = true } }));
            Assert.True(store.Load().Settings.SlideBack!.Enabled);
        }
        finally { folder.Delete(true); }
    }
}

[Collection("UiText")]
public sealed class SlideBackSettingsTests
{
    private static void Set(SettingsWindow window, string field, object value) =>
        typeof(SettingsWindow).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, value);

    [Fact]
    public void TheSwitchSavesAndFollowsChangesMadeElsewhere() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        UiText.Current.SetLanguage(AppLanguage.English);
        var folder = Directory.CreateTempSubdirectory("dockhaven-slide-");
        try
        {
            var preferences = new ApplicationPreferences(new DockSettingsStore(Path.Combine(folder.FullName, "settings.json")));
            // Only the panel's builder is run: the whole window cannot load its pictures inside the test host.
            var window = (SettingsWindow)RuntimeHelpers.GetUninitializedObject(typeof(SettingsWindow));
            Set(window, "_preferences", preferences);
            var refreshes = new List<Action>();
            Set(window, "_featureRefreshes", refreshes);
            var panel = new StackPanel();
            typeof(SettingsWindow).GetMethod("BuildSlideBackPanel", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [panel]);
            var toggle = Assert.Single(ScreenReader.Walk(panel).OfType<CheckBox>());

            Assert.False(toggle.IsChecked);
            Assert.Equal(UiText.Get("SlideBack_Switch"), AutomationProperties.GetName(toggle));
            toggle.IsChecked = true;
            Assert.True(preferences.Current.SlideBack!.Enabled);
            toggle.IsChecked = false;
            Assert.False(preferences.Current.SlideBack!.Enabled);

            preferences.Save(preferences.Current with { SlideBack = new() { Enabled = true } });
            Assert.Single(refreshes)();
            Assert.True(toggle.IsChecked);
        }
        finally
        {
            folder.Delete(true);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });
}
