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
        var mouse = new DesktopClicks(dragX: 4, dragY: 4, act => act(), (px, py) => presses.Add((px, py)), () => clicks++);
        Assert.False(mouse.Hear(new HookMouse(0x0201, 100, 100, 0))); // never swallowed
        Assert.False(mouse.Hear(new HookMouse(0x0200, 400, 400, 0)));
        Assert.False(mouse.Hear(new HookMouse(0x0202, x, y, 0)));
        Assert.Equal([(100, 100)], presses);
        Assert.Equal(click ? 1 : 0, clicks);
    }

    [Fact]
    public void Only_the_message_Windows_calls_the_left_button_counts()
    {
        // Windows swaps the buttons of a left-handed person before the hook hears them: the first button arrives as the left one.
        var clicks = 0;
        var mouse = new DesktopClicks(4, 4, act => act(), (_, _) => { }, () => clicks++);
        mouse.Hear(new HookMouse(0x0204, 1, 1, 0));
        mouse.Hear(new HookMouse(0x0205, 1, 1, 0)); // the other button opens the desktop's menu
        Assert.Equal(0, clicks);
        mouse.Hear(new HookMouse(0x0201, 1, 1, 0));
        mouse.Hear(new HookMouse(0x0202, 1, 1, 0));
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

/// <summary>What the window filter and the end of the session rely on, read from the source.</summary>
public sealed class DesktopRevealSourceTests
{
    private static string Source(string file)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "App.xaml.cs"))) folder = folder.Parent!;
        return File.ReadAllText(Path.Combine(folder.FullName, file));
    }

    [Theory]
    [InlineData("MainWindow.xaml", "ShowInTaskbar=\"False\"")]                 // the dock
    [InlineData("DockWindow.cs", "ShowInTaskbar = false;")]                    // further docks
    [InlineData("DesktopWidgets/DeskWidgetWindow.cs", "ShowInTaskbar = false;")]
    [InlineData("IslandWindow.cs", "ShowInTaskbar = false;")]
    [InlineData("EdgePanel.cs", "ShowInTaskbar = false;")]                     // the top bar and the side panels
    [InlineData("Overlays.cs", "ShowInTaskbar = false;")]
    public void The_windows_that_must_not_bring_the_others_back_have_no_taskbar_button(string file, string declaration) =>
        Assert.Contains(declaration, Source(file));

    [Theory]
    [InlineData("App.Exit.cs", "_reveal?.PutBackNow();")]                       // also when an installer closes the dock
    [InlineData("Services/DesktopRevealWindows.cs", "SystemEvents.SessionEnding += ")]
    public void The_end_of_the_session_puts_the_windows_back(string file, string call) => Assert.Contains(call, Source(file));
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
        _reveal = new(_mover, _windows, _desk, _pictures, () => true, Later);
    }

    /// <summary>The later looks, run by hand: no test waits.</summary>
    private readonly List<Waiting> _looks = [];
    private IDisposable Later(TimeSpan time, Action then)
    {
        var look = new Waiting(then);
        _looks.Add(look);
        return look;
    }

    private sealed class Waiting(Action then) : IDisposable
    {
        private bool _done;
        public void Dispose() => _done = true;
        internal bool Run()
        {
            if (_done) return false;
            _done = true;
            then();
            return true;
        }
    }

    /// <summary>Runs what waits, and what that puts off again, and counts it.</summary>
    private int Look()
    {
        var ran = 0;
        for (var at = 0; at < _looks.Count && at < 50; at++)
            if (_looks[at].Run()) ran++;
        return ran;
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
        public void Drop(nint window)
        {
            Dropped.Add(window);
            StripsShown.RemoveAll(strip => strip.Window == window);
        }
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
    public void The_place_from_before_holds_when_the_move_back_is_done_later()
    {
        var tiled = new Int32Rect(0, 0, 960, 1040);
        _mover.Move(1, tiled, MoveSource.Tiling);
        _reveal.Toggle();
        _windows[1].Later = true; // the real call only posts the move
        _reveal.Toggle();
        Assert.Equal(new Int32Rect(-936, 0, 960, 1040), _windows[1].Bounds); // still aside: only posted
        _windows[1].Arrive();
        Assert.Equal(tiled, _windows[1].Bounds);
        Look();
        _windows[1].Later = false;
        _mover.PutBack(MoveSource.Tiling);
        Assert.Equal(First, _windows[1].Bounds);
    }

    /// <summary>Release review finding 2: a queued return is not a return.</summary>
    [Fact]
    public void A_window_that_rejects_the_return_keeps_its_line_and_gets_its_strip_again()
    {
        _reveal.Toggle();
        _windows[1].Ignores = true;
        _reveal.Toggle();
        Assert.Empty(_pictures.StripsShown); // not before it has had its time
        Assert.InRange(Look(), 2, 5);        // a few tries, then no more

        Assert.Equal([new RevealSlide(1, FirstAside, new(0, 100, 24, 600))], _pictures.StripsShown);
        Assert.Single(File.ReadAllLines(Journal));
        Assert.Equal(1, _desk.Watching);

        _windows[1].Ignores = false;
        _pictures.Clicked(1);
        Assert.Equal(First, _windows[1].Bounds);
        Assert.Empty(_pictures.StripsShown);
        Assert.False(File.Exists(Journal));
        Assert.Equal(0, _desk.Watching);
        Look();
        Assert.Empty(_pictures.StripsShown);
    }

    [Fact]
    public void A_window_that_is_only_late_gets_no_strip()
    {
        _reveal.Toggle();
        _windows[1].Later = true;
        _reveal.Toggle();
        _windows[1].Arrive();
        _windows[1].Later = false;

        Assert.Equal(1, Look());

        Assert.Empty(_pictures.StripsShown);
        Assert.False(File.Exists(Journal));
        Assert.Equal(0, _desk.Watching);
    }

    [Fact]
    public void A_display_change_before_the_look_leaves_what_the_person_has_moved_since()
    {
        _reveal.Toggle();
        _windows[1].Later = true;
        _reveal.Toggle();
        _windows[1].Arrive();
        _windows[1].Later = false;
        var theirs = new Int32Rect(300, 200, 700, 500);
        _windows[1].Bounds = theirs;

        _reveal.DisplaysChanged();
        _mover.PutBackAll();

        Assert.Equal(theirs, _windows[1].Bounds);
    }

    [Fact]
    public void Switched_off_a_late_window_is_still_seen_back_and_a_rejecting_one_keeps_its_line_without_a_strip()
    {
        _reveal.Toggle();
        _windows[1].Later = true;
        _windows[2].Ignores = true;
        _reveal.Off();
        _windows[1].Arrive();
        _windows[1].Later = false;

        Look();

        Assert.Empty(_pictures.StripsShown);
        Assert.Equal("2 ", Assert.Single(File.ReadAllLines(Journal))[..2]);
    }

    [Fact]
    public void A_window_Windows_moved_with_the_displays_still_returns_to_its_place()
    {
        _reveal.Toggle();
        _windows[1].Bounds = new(-500, 90, 640, 480); // another scale or layout: Windows moved and sized it itself
        _windows[2].Bounds = new(1200, 180, 640, 480);
        _reveal.DisplaysChanged();
        Assert.False(_pictures.Animated);
        Assert.Equal((First, Second), (_windows[1].Bounds, _windows[2].Bounds));
    }

    [Fact]
    public void A_window_that_cannot_come_back_at_a_display_change_comes_back_later()
    {
        _reveal.Toggle();
        _windows[1].Traits = WindowTraits.Hidden;
        _windows[1].Bounds = new(-500, 90, 640, 480);
        _reveal.DisplaysChanged();
        _windows[1].Traits = WindowTraits.None;
        _reveal.SwitchedTo(1);
        Assert.Equal(First, _windows[1].Bounds);
    }

    [Fact]
    public void At_the_end_of_the_session_every_window_is_back_at_once()
    {
        _reveal.Toggle();
        _reveal.PutBackNow();
        Assert.False(_reveal.Aside);
        Assert.Equal((First, Second), (_windows[1].Bounds, _windows[2].Bounds));
        Assert.Empty(_pictures.StripsShown);
        Assert.Equal(0, _desk.Watching);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void The_end_of_the_session_does_not_wait_for_a_way_back_that_is_running()
    {
        _reveal.Toggle();
        _pictures.Held = true;
        _reveal.Toggle(); // the slide back runs, the windows are still aside
        _reveal.PutBackNow();
        Assert.Equal((First, Second), (_windows[1].Bounds, _windows[2].Bounds));
        Assert.Equal(0, _desk.Watching);
    }

    [Fact]
    public void A_hung_window_stays_in_the_journal_at_the_end_of_the_session()
    {
        _reveal.Toggle();
        _windows[1].Traits = WindowTraits.Hung;
        _reveal.PutBackNow();
        Assert.Equal(FirstAside, _windows[1].Bounds);
        Assert.Equal(Second, _windows[2].Bounds);
        Assert.True(File.Exists(Journal));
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

[Collection("UiText")]
public sealed class DesktopRevealSettingsTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dockhaven-reveal-");
    private string File_ => Path.Combine(_folder.FullName, "feature-settings.json");

    public void Dispose() => _folder.Delete(true);

    [Fact]
    public void It_is_off_at_first_and_survives_saving()
    {
        File.WriteAllText(File_, """{ "Size": 40 }"""); // a file from before the feature
        var store = new DockSettingsStore(File_);
        Assert.NotEqual(true, store.Load().Settings.DesktopReveal?.Enabled);
        Assert.Null(store.Save(store.Load().Settings with { DesktopReveal = new() { Enabled = true } }));
        Assert.True(store.Load().Settings.DesktopReveal!.Enabled);
    }

    [Fact]
    public void A_restored_backup_never_switches_the_mouse_listening_on()
    {
        var backup = new Dictionary<string, byte[]> { ["feature-settings.json"] = """{ "DesktopReveal": { "Enabled": true } }"""u8.ToArray() };
        SettingsBackup.Restore(_folder.FullName, backup);
        Assert.NotEqual(true, new DockSettingsStore(File_).Load().Settings.DesktopReveal?.Enabled);

        // A second folder: a restored file takes no more saves until the dock has restarted.
        var mine = _folder.CreateSubdirectory("mine").FullName;
        File.WriteAllText(Path.Combine(mine, "feature-settings.json"), """{ "DesktopReveal": { "Enabled": true } }""");
        SettingsBackup.Restore(mine, new Dictionary<string, byte[]> { ["feature-settings.json"] = """{ "DesktopReveal": { "Enabled": false } }"""u8.ToArray() });
        Assert.True(new DockSettingsStore(Path.Combine(mine, "feature-settings.json")).Load().Settings.DesktopReveal!.Enabled); // this PC's own choice stays
    }

    [Fact]
    public void The_switch_saves_and_follows_changes_made_elsewhere() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        UiText.Current.SetLanguage(AppLanguage.English);
        var preferences = new ApplicationPreferences(new DockSettingsStore(File_));
        // Only the panel's builder is run: the whole window cannot load its pictures inside the test host.
        var window = (SettingsWindow)RuntimeHelpers.GetUninitializedObject(typeof(SettingsWindow));
        void Set(string field, object value) => typeof(SettingsWindow).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, value);
        var refreshes = new List<Action>();
        Set("_preferences", preferences);
        Set("_featureRefreshes", refreshes);
        var panel = new StackPanel();
        try
        {
            typeof(SettingsWindow).GetMethod("BuildDesktopRevealPanel", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [panel]);
            var toggle = Assert.Single(ScreenReader.Walk(panel).OfType<CheckBox>());
            Assert.False(toggle.IsChecked);
            Assert.Equal(UiText.Get("DesktopRevealSetting"), AutomationProperties.GetName(toggle));
            toggle.IsChecked = true;
            Assert.True(preferences.Current.DesktopReveal!.Enabled);
            toggle.IsChecked = false;
            Assert.False(preferences.Current.DesktopReveal!.Enabled);
            preferences.Save(preferences.Current with { DesktopReveal = new() { Enabled = true } });
            Assert.Single(refreshes)();
            Assert.True(toggle.IsChecked);
        }
        finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
    });
}

/// <summary>
/// The real calls, on windows of the test that lie far off every display: the pictures, their place above their window, the
/// click on a strip and the order on top of each other. No window of anyone else is touched.
/// </summary>
public sealed class DesktopRevealWindowsTests
{
    private const int Away = -20000;

    private static HwndSource Window(int x, int more = 0) => new(new HwndSourceParameters("reveal test")
        { WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x08000000 | more, PositionX = x, PositionY = Away, Width = 400, Height = 300 });

    private static List<nint> Pictures()
    {
        var found = new List<nint>();
        EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
        {
            var title = new System.Text.StringBuilder(32);
            GetWindowText(window, title, title.Capacity);
            if (title.ToString() == "Dockhaven" && IsWindowVisible(window)) found.Add(window);
            return true;
        }, 0);
        return found;
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    [Fact]
    public void A_strip_lies_above_its_window_takes_the_click_and_goes_when_dropped() => Sta.Run(() =>
    {
        using var first = Window(Away);
        var pictures = new RevealPictures(Dispatcher.CurrentDispatcher);
        var clicked = new List<nint>();
        var strip = new Int32Rect(Away + 376, Away, 24, 300);
        try
        {
            pictures.Strips([new(first.Handle, new(Away, Away, 400, 300), strip)], clicked.Add);
            var picture = Assert.Single(Pictures());
            Assert.Equal(strip, Displays.Bounds(picture));
            Assert.True(IsAbove(picture, first.Handle));
            Assert.Equal(0, GetWindowLong(picture, -20) & 0x8); // not on top of everything
            SendMessage(picture, 0x0202 /* WM_LBUTTONUP */, 0, 0);
            Assert.Empty(clicked); // posted: the click closes the strip it came from
            Pump();
            Assert.Equal([first.Handle], clicked);
            pictures.Drop(first.Handle);
            Assert.Empty(Pictures());
        }
        finally { pictures.Clear(); }
    });

    // Not "right above": another program can put a window of its own in between at any moment.
    private static bool IsAbove(nint window, nint below)
    {
        while ((below = GetWindow(below, 3 /* GW_HWNDPREV */)) != 0)
            if (below == window) return true;
        return false;
    }

    [Fact]
    public void The_strip_of_an_always_on_top_window_lies_above_it() => Sta.Run(() =>
    {
        using var onTop = Window(Away, 0x8 /* WS_EX_TOPMOST */);
        var pictures = new RevealPictures(Dispatcher.CurrentDispatcher);
        try
        {
            pictures.Strips([new(onTop.Handle, new(Away, Away, 400, 300), new(Away + 376, Away, 24, 300))], _ => { });
            var picture = Assert.Single(Pictures());
            Assert.True(IsAbove(picture, onTop.Handle));
            Assert.Equal(0x8, GetWindowLong(picture, -20) & 0x8);
        }
        finally { pictures.Clear(); }
    });

    /// <summary>The strip is put after the window above its own; that one can close or change places at the very moment.</summary>
    [Fact]
    public void The_strip_lies_above_its_window_while_other_windows_come_and_go() => Sta.Run(() =>
    {
        using var stop = new CancellationTokenSource();
        var others = new Thread(() =>
        {
            while (!stop.IsCancellationRequested) Window(Away, 0x8 /* WS_EX_TOPMOST */).Dispose();
        });
        others.SetApartmentState(ApartmentState.STA);
        others.Start();
        try
        {
            using var onTop = Window(Away, 0x8);
            var pictures = new RevealPictures(Dispatcher.CurrentDispatcher);
            for (var i = 0; i < 150; i++)
            {
                pictures.Strips([new(onTop.Handle, new(Away, Away, 400, 300), new(Away + 376, Away, 24, 300))], _ => { });
                try { Assert.True(IsAbove(Assert.Single(Pictures()), onTop.Handle), $"round {i}"); }
                finally { pictures.Clear(); }
            }
        }
        finally
        {
            stop.Cancel();
            others.Join();
        }
    });

    // 6: which windows of Dockhaven's own a person switches to. The handles only: none of these is shown.
    [Fact]
    public void Of_Dockhavens_own_windows_only_those_Alt_Tab_lists_bring_the_windows_back() => Sta.Run(() =>
    {
        // Tool windows far off every display, so that no taskbar button appears on this PC: the style is the other filter's part.
        static bool Listed(bool inTaskbar)
        {
            var window = new System.Windows.Window
                { ShowInTaskbar = inTaskbar, ShowActivated = false, WindowStyle = WindowStyle.ToolWindow, Left = Away, Top = Away, Width = 300, Height = 200 };
            window.Show();
            try { return DesktopRevealHost.InAltTab(new WindowInteropHelper(window).Handle); }
            finally { window.Close(); }
        }
        Assert.True(Listed(inTaskbar: true));    // Settings, About and the other real windows
        Assert.False(Listed(inTaskbar: false));  // the dock, the bars, widgets, the island
        using var popup = Window(Away);
        popup.RootVisual = new Border();
        Assert.False(DesktopRevealHost.InAltTab(popup.Handle));              // menus and stacks are pop-ups
        using var strip = Window(Away);
        Assert.False(DesktopRevealHost.InAltTab(strip.Handle));              // the strips and pictures
        Dispatcher.CurrentDispatcher.InvokeShutdown();
    });

    [Fact]
    public void While_windows_are_aside_Dockhavens_own_windows_are_heard_too() => Sta.Run(() =>
    {
        var host = (IRevealDesk)RuntimeHelpers.GetUninitializedObject(typeof(DesktopRevealHost));
        using var watch = host.Watch(null!); // no event is delivered here: nothing pumps
        var ranges = (System.Collections.IDictionary)typeof(WindowEvents)
            .GetField("_ranges", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(WindowEvents.Shared)!;
        Assert.Contains((WindowEvents.Foreground, WindowEvents.Foreground, true), ranges.Keys.Cast<(uint, uint, bool)>());
    });

    [Fact]
    public void The_pictures_of_a_slide_cover_first_and_go_after_the_windows_arrived() => Sta.Run(() =>
    {
        using var first = Window(Away);
        var pictures = new RevealPictures(Dispatcher.CurrentDispatcher);
        var steps = new List<(string, int)>();
        var frame = new Int32Rect(Away, Away, 400, 300);
        RevealSlide[] slides = [new(first.Handle, frame, new(Away - 376, Away, 400, 300))];
        try
        {
            pictures.Slide(slides, animate: true, () => steps.Add(("covered", Pictures().Count)), () => steps.Add(("arrived", Pictures().Count)));
            Assert.Equal([("covered", 1)], steps);
            pictures.Finish();
            Assert.Equal([("covered", 1), ("arrived", 1)], steps);
            Assert.Empty(Pictures());

            steps.Clear();
            pictures.Slide(slides, animate: false, () => steps.Add(("covered", Pictures().Count)), () => steps.Add(("arrived", Pictures().Count)));
            Assert.Equal([("covered", 0), ("arrived", 0)], steps);
        }
        finally { pictures.Clear(); }
    });

    [Fact]
    public void Restacking_puts_each_window_under_the_one_before_it() => Sta.Run(() =>
    {
        using var a = Window(Away);
        using var b = Window(Away);
        using var c = Window(Away);
        // Without the constructor: that one hooks the mouse.
        var host = (IRevealDesk)RuntimeHelpers.GetUninitializedObject(typeof(DesktopRevealHost));
        foreach (var order in new[] { new[] { a.Handle, b.Handle, c.Handle }, [c.Handle, a.Handle, b.Handle] })
        {
            host.Restack(order);
            Pump(); // posted
            // Walked, since Windows keeps helper windows of its own in between.
            var seen = new List<nint>();
            for (var window = GetWindow(order[0], 0 /* GW_HWNDFIRST */); window != 0; window = GetWindow(window, 2 /* GW_HWNDNEXT */))
                if (order.Contains(window)) seen.Add(window);
            Assert.Equal(order, seen);
        }
        Assert.All(host.Screens(), screen => Assert.True(screen.Strip >= 24 && screen.Work.Width > 0));
    });

    private delegate bool WindowCallback(nint window, nint data);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint thread, WindowCallback callback, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, System.Text.StringBuilder text, int capacity);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll")] private static extern nint SendMessage(nint window, int message, nint w, nint l);
}
