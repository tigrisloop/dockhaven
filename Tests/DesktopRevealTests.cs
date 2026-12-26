using System.IO;
using System.Windows;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Click the wallpaper to show the desktop. No real window is looked at or moved here.</summary>
public sealed class DesktopRevealRuleTests
{
    private static RevealScreen Screen(int x, int left = 0) => new(new(x, 0, 1920, 1080), new(x + left, 0, 1920 - left, 1040), 24);
    private static readonly RevealScreen[] One = [Screen(0)];

    private static Int32Rect Frame(int x, int y = 100) => new(x, y, 800, 600);

    [Fact]
    public void A_window_slides_to_the_nearer_side_and_leaves_a_strip()
    {
        Assert.Equal(Frame(-776), DesktopReveal.Target(Frame(100), One));
        Assert.Equal(Frame(1896), DesktopReveal.Target(Frame(1000), One));
    }

    [Fact]
    public void It_never_slides_onto_another_display()
    {
        RevealScreen[] two = [Screen(0), Screen(1920)];
        Assert.Equal(Frame(-776), DesktopReveal.Target(Frame(1000), two));  // the right side leads to the second display
        Assert.Equal(Frame(3816), DesktopReveal.Target(Frame(2000), two));
    }

    [Fact]
    public void Between_two_displays_it_goes_up_or_down()
    {
        RevealScreen[] three = [Screen(0), Screen(1920), Screen(3840)];
        Assert.Equal(Frame(2020, -576), DesktopReveal.Target(Frame(2020), three));
    }

    [Fact]
    public void The_strip_stays_beside_a_taskbar_on_the_left_and_above_one_at_the_bottom()
    {
        Assert.Equal(Frame(-716), DesktopReveal.Target(Frame(100), [Screen(0, left: 60)]));
        Assert.Equal(Frame(-776, 1016), DesktopReveal.Target(Frame(100, 1030), One));
    }

    [Fact]
    public void A_window_on_no_display_stays() => Assert.Equal(Frame(9000), DesktopReveal.Target(Frame(9000), One));

    [Fact]
    public void The_strip_is_the_part_of_the_window_a_display_shows()
    {
        Assert.Equal(new Int32Rect(0, 100, 24, 600), DesktopReveal.Visible(Frame(-776), One));
        Assert.True(DesktopReveal.Visible(Frame(9000), One).IsEmpty);
    }

    [Theory]
    [InlineData(100, 100, true)]
    [InlineData(104, 96, true)]   // within the drag distance
    [InlineData(105, 100, false)] // a selection box
    [InlineData(100, 95, false)]
    public void A_click_is_down_and_up_within_the_drag_distance(int x, int y, bool click)
    {
        var clicks = 0;
        var presses = new List<(int, int)>();
        var mouse = new DesktopClicks(swapped: false, dragX: 4, dragY: 4, act => act(), (px, py) => presses.Add((px, py)), () => clicks++);
        Assert.False(mouse.Hear(new HookMouse(0x0201, 100, 100, 0))); // never swallowed
        Assert.False(mouse.Hear(new HookMouse(0x0200, 400, 400, 0)));
        Assert.False(mouse.Hear(new HookMouse(0x0202, x, y, 0)));
        Assert.Equal([(100, 100)], presses);
        Assert.Equal(click ? 1 : 0, clicks);
    }

    [Fact]
    public void The_other_button_is_the_first_one_when_the_buttons_are_swapped()
    {
        var clicks = 0;
        var mouse = new DesktopClicks(swapped: true, 4, 4, act => act(), (_, _) => { }, () => clicks++);
        mouse.Hear(new HookMouse(0x0201, 1, 1, 0));
        mouse.Hear(new HookMouse(0x0202, 1, 1, 0));
        Assert.Equal(0, clicks);
        mouse.Hear(new HookMouse(0x0204, 1, 1, 0));
        mouse.Hear(new HookMouse(0x0205, 1, 1, 0));
        Assert.Equal(1, clicks);
    }

    [Theory]
    [InlineData("Progman", false, false, true, false, true)]
    [InlineData("WorkerW", false, false, true, false, true)]
    [InlineData("WorkerW", false, false, true, true, false)]   // an icon is under the point
    [InlineData("Progman", false, false, true, null, false)]   // nobody can say: nothing moves
    [InlineData("Progman", false, true, true, true, true)]     // a live wallpaper hides the icons
    [InlineData("Progman", false, false, false, true, true)]   // the icons are switched off
    [InlineData("Progman", true, false, true, false, false)]   // the click only closes an open menu
    [InlineData("Notepad", false, true, false, false, false)]
    public void Empty_wallpaper_is_the_desktop_with_no_icon_under_the_point(string root, bool menu, bool video, bool icons, bool? icon, bool empty) =>
        Assert.Equal(empty, DesktopReveal.EmptyWallpaper(root, menu, video, icons, () => icon));

    [Theory]
    [InlineData(0L, "Notepad", true)]
    [InlineData(0x80L, "Notepad", false)]        // a tool window
    [InlineData(0x20L, "Overlay", false)]        // click-through
    [InlineData(0x08000000L, "Keyboard", false)] // never takes the focus
    [InlineData(0L, "Progman", false)]
    [InlineData(0L, "WorkerW", false)]
    [InlineData(0L, "Shell_TrayWnd", false)]
    [InlineData(0L, "Shell_SecondaryTrayWnd", false)]
    [InlineData(0L, "Windows.UI.Core.CoreWindow", false)] // Start, search, flyouts
    [InlineData(0L, "XamlExplorerHostIslandWindow", false)] // Alt+Tab
    public void Only_app_windows_move(long exStyle, string name, bool moves) => Assert.Equal(moves, DesktopReveal.IsAppWindow(exStyle, name));
}

/// <summary>The states: aside, back, and everything that happens in between, on windows that exist only here.</summary>
public sealed class DesktopRevealTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dh-reveal-" + Guid.NewGuid().ToString("N"));
    private readonly WindowMoverTests.FakeWindows _windows = new();
    private readonly FakeDesk _desk = new();
    private readonly FakePictures _pictures = new();
    private readonly WindowMover _mover;
    private readonly DesktopReveal _reveal;
    private string Journal => Path.Combine(_folder, "window-places.txt");

    private static readonly Int32Rect First = new(100, 100, 800, 600), Second = new(1000, 200, 800, 600),
        FirstAside = new(-776, 100, 800, 600), SecondAside = new(1896, 200, 800, 600);

    public DesktopRevealTests()
    {
        Directory.CreateDirectory(_folder);
        _windows[1].Bounds = First;
        _windows[2].Bounds = Second;
        _desk.All.AddRange([1, 2]);
        _mover = new(_windows, Journal, () => _windows.Now);
        _reveal = new(_mover, _windows, _desk, _pictures, () => true);
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private sealed class FakeDesk : IRevealDesk
    {
        internal readonly List<nint> All = [];
        internal readonly List<nint[]> Restacked = [];
        internal int Watching;
        public IReadOnlyList<nint> Windows() => All;
        public IReadOnlyList<RevealScreen> Screens() => [new(new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), 24)];
        public void Restack(IReadOnlyList<nint> topFirst) => Restacked.Add([.. topFirst]);
        public IDisposable Watch(DesktopReveal reveal) { Watching++; return new Stop(() => Watching--); }
        private sealed class Stop(Action stop) : IDisposable { public void Dispose() => stop(); }
    }

    /// <summary>Slides at once; with <see cref="Held"/> it waits for <see cref="Finish"/>, like a slide that is still running.</summary>
    private sealed class FakePictures : IRevealPictures
    {
        internal bool Held;
        internal List<RevealSlide> Shown = [], StripsShown = [];
        internal readonly List<nint> Dropped = [];
        internal bool Animated;
        internal Action<nint> Clicked = _ => { };
        private Action? _running;

        public void Slide(IReadOnlyList<RevealSlide> slides, bool animate, Action covered, Action arrived)
        {
            (Shown, StripsShown, Animated) = ([.. slides], [], animate);
            _running = () => { covered(); arrived(); };
            if (!Held) Finish();
        }

        public void Finish()
        {
            var running = _running;
            _running = null;
            running?.Invoke();
        }

        public void Strips(IReadOnlyList<RevealSlide> slides, Action<nint> clicked) => (StripsShown, Clicked) = ([.. slides], clicked);
        public void Drop(nint window) => Dropped.Add(window);
        public void Clear() { StripsShown = []; _running = null; }
    }

    [Fact]
    public void A_click_puts_every_window_aside_with_its_place_written_down_first()
    {
        var journalled = false;
        _windows[1].BeforeMove = () => journalled = File.Exists(Journal);
        _reveal.Toggle();
        Assert.True(journalled);
        Assert.True(_reveal.Aside);
        Assert.Equal(FirstAside, _windows[1].Bounds);
        Assert.Equal(SecondAside, _windows[2].Bounds);
        Assert.Equal([new RevealSlide(1, First, FirstAside), new RevealSlide(2, Second, SecondAside)], _pictures.Shown);
        Assert.Equal([new RevealSlide(1, FirstAside, new(0, 100, 24, 600)), new RevealSlide(2, SecondAside, new(1896, 200, 24, 600))], _pictures.StripsShown);
        Assert.Equal(1, _desk.Watching);
    }

    [Theory]
    [InlineData(WindowTraits.Elevated)]
    [InlineData(WindowTraits.FullScreen)]
    [InlineData(WindowTraits.Cloaked)]
    [InlineData(WindowTraits.Minimized)]
    [InlineData(WindowTraits.Hidden)]
    [InlineData(WindowTraits.Own)]
    [InlineData(WindowTraits.Hung)]
    [InlineData(WindowTraits.Parked)]
    [InlineData(WindowTraits.Dragged)]
    internal void Some_windows_are_never_moved(WindowTraits trait)
    {
        _windows[1].Traits = trait;
        _reveal.Toggle();
        Assert.Equal(First, _windows[1].Bounds);
        Assert.Equal(SecondAside, _windows[2].Bounds);
    }

    [Fact]
    public void With_nothing_to_move_nothing_happens()
    {
        _desk.All.Clear();
        _reveal.Toggle();
        Assert.False(_reveal.Aside);
        Assert.Equal(0, _desk.Watching);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void Another_click_returns_every_window_to_its_place_and_state()
    {
        _windows[1].Traits = WindowTraits.Maximized;
        _windows[1].Normal = new(300, 300, 500, 400);
        _reveal.Toggle();
        Assert.False(_windows[1].Traits.HasFlag(WindowTraits.Maximized)); // it cannot stand aside maximized
        _reveal.Toggle();
        Assert.False(_reveal.Aside);
        Assert.Equal(First, _windows[1].Bounds);
        Assert.Equal(WindowTraits.Maximized, _windows[1].Traits);
        Assert.Equal(Second, _windows[2].Bounds);
        Assert.Equal([new RevealSlide(1, FirstAside, First), new RevealSlide(2, SecondAside, Second)], _pictures.Shown);
        Assert.Empty(_pictures.StripsShown);
        Assert.Equal([1, 2], _desk.Restacked[^1]); // on top of each other as before
        Assert.Equal(0, _desk.Watching);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void Switching_to_a_window_brings_all_back_with_that_one_on_top()
    {
        _reveal.Toggle();
        _reveal.SwitchedTo(2);
        Assert.Equal((First, Second), (_windows[1].Bounds, _windows[2].Bounds));
        Assert.Equal([2, 1], _desk.Restacked[^1]);
    }

    [Fact]
    public void A_new_window_stays_on_top_of_the_ones_that_come_back()
    {
        _reveal.Toggle();
        _reveal.SwitchedTo(7);
        Assert.Equal([7, 1, 2], _desk.Restacked[^1]);
    }

    [Fact]
    public void A_click_on_a_strip_brings_all_back_and_switches_to_that_window()
    {
        _reveal.Toggle();
        _pictures.Clicked(2);
        Assert.Equal((First, Second), (_windows[1].Bounds, _windows[2].Bounds));
        Assert.Equal(2, _windows.Front);
        Assert.Equal([2, 1], _desk.Restacked[^1]);
    }

    [Fact]
    public void A_window_closed_while_aside_is_forgotten()
    {
        _reveal.Toggle();
        _reveal.Gone(1);
        Assert.Equal([1], _pictures.Dropped);
        _windows.All.Remove(1);
        _reveal.Toggle();
        Assert.Equal(Second, _windows[2].Bounds);
        Assert.False(File.Exists(Journal));
        Assert.Equal(0, _desk.Watching);
    }

    [Fact]
    public void What_a_window_command_moved_stays_there()
    {
        _reveal.Toggle();
        var half = new Int32Rect(0, 0, 960, 1040);
        Assert.Equal(MoveResult.Moved, _mover.Move(1, half, MoveSource.User));
        _reveal.Toggle();
        Assert.Equal(half, _windows[1].Bounds);
        Assert.Equal(Second, _windows[2].Bounds);
    }

    [Theory]
    [InlineData(MoveSource.SlideBack)]
    [InlineData(MoveSource.Tiling)]
    [InlineData(MoveSource.DisplayRestore)]
    internal void No_automatic_feature_drags_a_window_back_while_it_is_aside(MoveSource source)
    {
        _reveal.Toggle();
        Assert.Equal(MoveResult.Outranked, _mover.Move(1, First, source));
        _reveal.Toggle();
        Assert.Equal(MoveResult.Moved, _mover.Move(1, new(0, 0, 960, 1040), source));
    }

    [Fact]
    public void A_window_that_cannot_come_back_now_comes_back_later()
    {
        _reveal.Toggle();
        _windows[1].Traits = WindowTraits.Hidden;
        _reveal.Toggle();
        Assert.Equal(FirstAside, _windows[1].Bounds);
        Assert.Equal(1, _desk.Watching); // still listening for it
        _windows[1].Traits = WindowTraits.None;
        _reveal.SwitchedTo(1);
        Assert.Equal(First, _windows[1].Bounds);
        Assert.Equal(0, _desk.Watching);
    }

    [Fact]
    public void A_window_another_feature_placed_goes_back_to_where_the_click_found_it()
    {
        var tiled = new Int32Rect(0, 0, 960, 1040);
        _mover.Move(1, tiled, MoveSource.Tiling);
        _reveal.Toggle();
        _reveal.Toggle();
        Assert.Equal(tiled, _windows[1].Bounds);
        _mover.PutBack(MoveSource.Tiling); // and Tiling still knows the place before it
        Assert.Equal(First, _windows[1].Bounds);
    }

    [Fact]
    public void A_second_click_during_the_slide_ends_it_and_returns()
    {
        _pictures.Held = true;
        _reveal.Toggle();
        Assert.Equal(First, _windows[1].Bounds); // the pictures do not cover the windows yet
        _reveal.Toggle();
        Assert.Equal(FirstAside, _windows[1].Bounds); // the first slide is done, the way back runs
        _pictures.Finish();
        Assert.Equal((First, Second), (_windows[1].Bounds, _windows[2].Bounds));
        Assert.False(_reveal.Aside);
    }

    [Fact]
    public void A_change_of_displays_or_a_lock_brings_all_back_at_once()
    {
        _reveal.Toggle();
        _reveal.BringBack(animate: false);
        Assert.False(_pictures.Animated);
        Assert.Equal((First, Second), (_windows[1].Bounds, _windows[2].Bounds));
    }

    [Fact]
    public void Switching_it_off_brings_all_back_and_stops_listening()
    {
        _reveal.Toggle();
        _windows[1].Traits = WindowTraits.Hidden;
        _reveal.Off();
        Assert.Equal(Second, _windows[2].Bounds);
        Assert.Equal(0, _desk.Watching);
        Assert.True(File.Exists(Journal)); // the hidden one is put back on exit or at the next start
    }

    [Fact]
    public void After_a_crash_the_next_start_puts_the_windows_back()
    {
        _windows[1].Traits = WindowTraits.Maximized;
        _reveal.Toggle();
        new WindowMover(_windows, Journal, () => _windows.Now).RecoverAfterCrash();
        Assert.Equal((First, Second), (_windows[1].Bounds, _windows[2].Bounds));
        Assert.Equal(WindowTraits.Maximized, _windows[1].Traits);
    }
}
