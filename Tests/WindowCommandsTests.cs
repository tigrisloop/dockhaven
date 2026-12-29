using System.IO;
using System.Windows;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

[Collection("UiText")]
public sealed class WindowCommandsTests
{
    private static Int32Rect R(int x, int y, int width, int height) => new(x, y, width, height);

    // ---- Where a command puts a window: work areas of made-up displays, in that display's own pixels ----

    /// <summary>Each row: a work area (what the dock and the taskbar leave), and the left half, right half, three thirds and "almost maximized" in it.</summary>
    public static TheoryData<string, Int32Rect, Int32Rect, Int32Rect, Int32Rect, Int32Rect, Int32Rect, Int32Rect> Screens => new()
    {
        { "1080p, dock at the bottom", R(0, 0, 1920, 1000),
            R(0, 0, 960, 1000), R(960, 0, 960, 1000), R(0, 0, 640, 1000), R(640, 0, 640, 1000), R(1280, 0, 640, 1000), R(96, 50, 1728, 900) },
        { "4K at 150 percent, dock at the top", R(0, 90, 3840, 2070),
            R(0, 90, 1920, 2070), R(1920, 90, 1920, 2070), R(0, 90, 1280, 2070), R(1280, 90, 1280, 2070), R(2560, 90, 1280, 2070), R(192, 194, 3456, 1863) },
        { "left of the primary, dock on its left side", R(-1840, 0, 1840, 1040),
            R(-1840, 0, 920, 1040), R(-920, 0, 920, 1040), R(-1840, 0, 613, 1040), R(-1227, 0, 614, 1040), R(-613, 0, 613, 1040), R(-1748, 52, 1656, 936) },
        { "dock on the right side", R(0, 0, 1365, 768),
            R(0, 0, 682, 768), R(682, 0, 683, 768), R(0, 0, 455, 768), R(455, 0, 455, 768), R(910, 0, 455, 768), R(68, 38, 1228, 691) },
        // Portrait: thirds are bands from the top, a third of the width would be too narrow for most programs.
        { "portrait", R(1920, 0, 1080, 1860),
            R(1920, 0, 540, 1860), R(2460, 0, 540, 1860), R(1920, 0, 1080, 620), R(1920, 620, 1080, 620), R(1920, 1240, 1080, 620), R(1974, 93, 972, 1674) }
    };

    [Theory]
    [MemberData(nameof(Screens))]
    public void HalvesThirdsAndAlmostMaximizeFillTheirShareOfTheWorkArea(string screen, Int32Rect work,
        Int32Rect leftHalf, Int32Rect rightHalf, Int32Rect first, Int32Rect middle, Int32Rect last, Int32Rect almost)
    {
        _ = screen;
        Assert.Equal(leftHalf, WindowCommands.Area(WindowCommandId.LeftHalf, work));
        Assert.Equal(rightHalf, WindowCommands.Area(WindowCommandId.RightHalf, work));
        Assert.Equal(first, WindowCommands.Area(WindowCommandId.FirstThird, work));
        Assert.Equal(middle, WindowCommands.Area(WindowCommandId.MiddleThird, work));
        Assert.Equal(last, WindowCommands.Area(WindowCommandId.LastThird, work));
        Assert.Equal(almost, WindowCommands.Area(WindowCommandId.AlmostMaximize, work));
    }

    [Fact]
    public void CentreKeepsTheSizeAndNeverLeavesTheWorkArea()
    {
        Assert.Equal(R(560, 200, 800, 600), WindowCommands.Centred(R(100, 100, 800, 600), R(0, 0, 1920, 1000)));
        Assert.Equal(R(-1840, 0, 1840, 1040), WindowCommands.Centred(R(0, 0, 3000, 2000), R(-1840, 0, 1840, 1040)));
    }

    /// <summary>A window takes the same share of the next display's work area, so a half stays a half whatever the two scales are.</summary>
    [Fact]
    public void TheNextDisplayGivesTheWindowTheSameShareOfItsWorkArea()
    {
        var laptop = R(0, 0, 1920, 1040);
        var wide = R(1920, 0, 2560, 1390);
        Assert.Equal(R(3200, 0, 1280, 1390), WindowCommands.Across(R(960, 0, 960, 1040), laptop, wide));
        Assert.Equal(R(960, 0, 960, 1040), WindowCommands.Across(R(3200, 0, 1280, 1390), wide, laptop));
        // Hanging over an edge: brought inside.
        Assert.Equal(R(1920, 0, 1280, 695), WindowCommands.Across(R(-300, -50, 960, 520), laptop, wide));
    }

    // ---- The commands on windows ----

    private const int Sizable = 0x00040000 | 0x00010000 | 0x00020000; // WS_THICKFRAME, WS_MAXIMIZEBOX, WS_MINIMIZEBOX
    private static readonly Int32Rect Work = R(0, 0, 1920, 1040);

    /// <summary>The runner over made-up windows: 1 and 2 on a 1920 by 1080 display with a 40 pixel bar at the bottom.</summary>
    private sealed class Desk : IDisposable
    {
        internal readonly WindowMoverTests.FakeWindows Windows = new();
        internal readonly Dictionary<nint, int> Styles = [];
        internal readonly Dictionary<nint, uint> Dpi = [];          // by display handle
        internal readonly Dictionary<nint, nint> Owners = [];
        internal readonly List<nint> Open = [1, 2], Minimized = [];
        internal readonly List<(string Key, int Count)> Notes = [];
        internal readonly WindowCommandRunner Run;
        internal readonly WindowMover Mover;
        private readonly string _folder = Directory.CreateTempSubdirectory("dh-commands-").FullName;

        internal Desk() => Run = new(Windows, Mover = new WindowMover(Windows, Path.Combine(_folder, "window-places.txt")),
            () => Open, window => Styles.GetValueOrDefault(window, Sizable), Minimized.Add, display => Dpi.GetValueOrDefault(display.Handle, 96u),
            window => Owners.GetValueOrDefault(window), (key, count) => Notes.Add((key, count)), () => Windows.Now);

        internal Int32Rect At(nint window) => Windows[window].Bounds;
        internal void Do(WindowCommandId id, nint window = 1) => Run.Run(id, window);
        public void Dispose() => Directory.Delete(_folder, true);
    }

    [Fact]
    public void AHalfPutsTheVisibleFrameOnItAndTheWindowInFront()
    {
        using var desk = new Desk();
        desk.Windows[1].Border = _ => 7;
        desk.Do(WindowCommandId.RightHalf);
        Assert.Equal(R(960, 0, 960, 1040), desk.Windows.Rects(1)!.Value.Frame);
        Assert.Equal(1, desk.Windows.Front);
        Assert.Empty(desk.Notes);
    }

    [Theory]
    [InlineData(nameof(WindowTraits.Elevated), "WindowCommands_Elevated")]
    [InlineData("Elevated, Hung", "WindowCommands_Elevated")] // Windows does not let the ping through to an elevated program
    [InlineData(nameof(WindowTraits.FullScreen), "WindowCommands_CannotMove")]
    [InlineData(nameof(WindowTraits.Hung), "WindowCommands_CannotMove")]
    public void AWindowThatCannotBeMovedIsLeftWithANote(string traits, string note)
    {
        using var desk = new Desk();
        desk.Windows[1].Traits = Enum.Parse<WindowTraits>(traits);
        foreach (var id in Enum.GetValues<WindowCommandId>().Where(id => id is not (WindowCommandId.MaximizeAll or WindowCommandId.MinimizeOthers)))
            desk.Do(id);
        Assert.Equal(0, desk.Windows[1].Moves);
        Assert.All(desk.Notes, said => Assert.Equal(note, said.Key));
        Assert.NotEmpty(desk.Notes);
    }

    /// <summary>Release review finding 3: asking whether a window answers costs up to 200 ms.</summary>
    [Fact]
    public void ACommandForAllWindowsDoesNotAskTheOnesItLeavesAlone()
    {
        using var desk = new Desk();
        desk.Windows[1].AnswersAfter = desk.Windows[2].AnswersAfter = 1000;
        desk.Styles[1] = desk.Styles[2] = 0; // no button to maximize by
        desk.Do(WindowCommandId.MaximizeAll, 0);
        Assert.Equal(0, desk.Windows.Now);
    }

    [Fact]
    public void ACommandForAllWindowsStopsAskingWhenItsTimeIsUp()
    {
        using var desk = new Desk();
        for (nint window = 3; window <= 20; window++)
        {
            desk.Windows.All[window] = new();
            desk.Open.Add(window);
        }
        foreach (var window in desk.Windows.All.Values) window.AnswersAfter = 1000;
        desk.Do(WindowCommandId.MaximizeAll, 0);
        Assert.InRange(desk.Windows.Now, 1, 1700);
    }

    [Fact]
    public void WithoutAWindowTheCommandSaysSo()
    {
        using var desk = new Desk();
        desk.Do(WindowCommandId.LeftHalf, 0);
        desk.Do(WindowCommandId.MinimizeOthers, 0);
        Assert.Equal(["WindowCommands_NoWindow", "WindowCommands_NoWindow"], desk.Notes.Select(n => n.Key));
        Assert.Empty(desk.Minimized);
    }

    [Fact]
    public void AWindowOfAFixedSizeKeepsItAndIsCentredInTheShare()
    {
        using var desk = new Desk();
        desk.Styles[1] = 0;
        desk.Do(WindowCommandId.RightHalf);
        Assert.Equal(R(1040, 220, 800, 600), desk.At(1));
    }

    [Fact]
    public void RestorePutsBackThePlaceFromBeforeTheFirstCommand()
    {
        using var desk = new Desk();
        var start = desk.At(1);
        desk.Do(WindowCommandId.LeftHalf);
        desk.Do(WindowCommandId.LastThird);
        desk.Do(WindowCommandId.Restore);
        Assert.Equal(start, desk.At(1));
        Assert.Empty(desk.Notes);

        desk.Do(WindowCommandId.Restore); // it is used up
        Assert.Equal("WindowCommands_NothingToRestore", Assert.Single(desk.Notes).Key);
    }

    [Fact]
    public void AWindowThePersonHasMovedSinceStartsAnewFromThere()
    {
        using var desk = new Desk();
        desk.Do(WindowCommandId.LeftHalf);
        var own = R(300, 200, 700, 500);
        desk.Windows[1].Bounds = own;
        desk.Do(WindowCommandId.RightHalf);
        desk.Do(WindowCommandId.Restore);
        Assert.Equal(own, desk.At(1));
    }

    [Fact]
    public void RestoreMaximizesAgainAWindowThatWasMaximizedBefore()
    {
        using var desk = new Desk();
        desk.Windows[1].Traits = WindowTraits.Maximized;
        desk.Windows[1].Normal = R(200, 200, 600, 400);
        desk.Do(WindowCommandId.LeftHalf);
        desk.Do(WindowCommandId.Restore);
        Assert.True(desk.Windows[1].Traits.HasFlag(WindowTraits.Maximized));
    }

    [Fact]
    public void AWindowRestoredFromMaximizedStaysInsideTheWorkArea()
    {
        using var desk = new Desk();
        desk.Windows[1].Traits = WindowTraits.Maximized;
        desk.Windows[1].Bounds = Work;
        desk.Windows[1].Normal = R(1500, 700, 800, 600); // under the bar at the bottom and over the right edge
        desk.Do(WindowCommandId.Restore);
        Assert.False(desk.Windows[1].Traits.HasFlag(WindowTraits.Maximized));
        Assert.Equal(R(1120, 440, 800, 600), desk.At(1));
        Assert.Empty(desk.Notes);
    }

    [Fact]
    public void CentreTakesTheRestoredSizeOfAMaximizedWindow()
    {
        using var desk = new Desk();
        desk.Windows[1].Traits = WindowTraits.Maximized;
        desk.Windows[1].Bounds = Work;
        desk.Windows[1].Normal = R(10, 10, 800, 600);
        desk.Do(WindowCommandId.Centre);
        Assert.Equal(R(560, 220, 800, 600), desk.At(1));
    }

    private static readonly Display Second = new(101, "B", R(1920, 0, 2560, 1390), false);

    [Fact]
    public void TheNextDisplayGoesRoundFromLeftToRight()
    {
        using var desk = new Desk();
        var third = new Display(102, "C", R(-1280, 0, 1280, 1000), false);
        desk.Windows.Displays = [WindowMoverTests.FakeWindows.Primary, Second, third]; // as Windows lists them: the primary one first
        desk.Do(WindowCommandId.LeftHalf);
        desk.Do(WindowCommandId.NextDisplay);
        Assert.Equal(R(1920, 0, 1280, 1390), desk.At(1));
        desk.Do(WindowCommandId.NextDisplay);
        Assert.Equal(R(-1280, 0, 640, 1000), desk.At(1));
        desk.Do(WindowCommandId.NextDisplay);
        Assert.Equal(R(0, 0, 960, 1040), desk.At(1));
    }

    [Fact]
    public void AMaximizedWindowIsMaximizedOnTheNextDisplay()
    {
        using var desk = new Desk();
        desk.Windows.Displays = [WindowMoverTests.FakeWindows.Primary, Second];
        desk.Windows[1].Traits = WindowTraits.Maximized;
        desk.Windows[1].Bounds = Work;
        desk.Windows[1].Normal = R(0, 0, 960, 520);
        desk.Do(WindowCommandId.NextDisplay);
        Assert.True(desk.Windows[1].Traits.HasFlag(WindowTraits.Maximized));
        Assert.Equal(R(1920, 0, 1280, 695), desk.At(1)); // the fake keeps the restore rectangle it was maximized from
    }

    [Fact]
    public void RestoreBringsAMaximizedWindowBackFromTheNextDisplay()
    {
        using var desk = new Desk();
        desk.Windows.Displays = [WindowMoverTests.FakeWindows.Primary, Second];
        desk.Windows[1].Traits = WindowTraits.Maximized;
        desk.Windows[1].Bounds = Work;
        desk.Windows[1].Normal = R(0, 0, 960, 520);
        desk.Do(WindowCommandId.NextDisplay);

        desk.Do(WindowCommandId.Restore);

        Assert.True(desk.Windows[1].Traits.HasFlag(WindowTraits.Maximized));
        Assert.Equal(Work, desk.At(1));
        // Windows leaves a maximized window on its display, whatever place it is given: it is restored first.
        Assert.False(desk.Windows[1].PutBackOntoMaximized);
        Assert.Empty(desk.Notes);
    }

    // ---- A program that chooses its own size ----

    [Fact]
    public void AWindowThatKeepsItsSmallestSizeStaysInsideTheWorkArea()
    {
        using var desk = new Desk();
        desk.Windows[1].Takes = asked => new(asked.X, asked.Y, Math.Max(asked.Width, 940), asked.Height);

        desk.Do(WindowCommandId.LastThird);
        Assert.Equal(R(980, 0, 940, 1040), desk.At(1));

        // On a smaller display beside it, inside that display's work area.
        desk.Windows.Displays = [WindowMoverTests.FakeWindows.Primary, new(101, "B", R(1920, 0, 1280, 700), false)];
        desk.Do(WindowCommandId.NextDisplay);
        Assert.Equal(R(2260, 0, 940, 700), desk.At(1));
        Assert.Empty(desk.Notes);
    }

    [Fact]
    public void AFixedSizeWindowIsAskedForItsSizeAtTheNextDisplaysScaling()
    {
        using var desk = new Desk();
        desk.Windows.Displays = [WindowMoverTests.FakeWindows.Primary, Second];
        desk.Dpi[Second.Handle] = 144;
        desk.Styles[1] = 0;
        desk.Windows[1].Bounds = R(100, 100, 400, 300);

        desk.Do(WindowCommandId.NextDisplay);
        Assert.Equal(R(2020, 110, 600, 450), desk.At(1));

        desk.Do(WindowCommandId.NextDisplay); // and back to 100 percent
        Assert.Equal((400, 300), (desk.At(1).Width, desk.At(1).Height));
        Assert.True(desk.At(1).X is >= 0 and < 1920 - 400);
    }

    // ---- A window owned by another one ----

    [Fact]
    public void MinimizeOthersLeavesTheOwnersOfTheWindowInFront()
    {
        using var desk = new Desk();
        desk.Windows.All[3] = new();
        desk.Windows.All[4] = new();
        desk.Open.AddRange([3, 4]);
        // Minimizing 3 or 4 would take window 1 with it: 3 owns it, and 4 owns 3.
        desk.Owners[1] = 3;
        desk.Owners[3] = 4;

        desk.Do(WindowCommandId.MinimizeOthers, 1);

        Assert.Equal([2], desk.Minimized);
    }

    [Fact]
    public void AnOwnedWindowWithATaskbarButtonIsTheTargetItself() => Sta.Run(() =>
    {
        using var main = new MenuTarget(visible: true);
        // Both hidden, so nothing appears on the taskbar of this PC.
        nint button = 0, plain = 0;
        main.Do(() =>
        {
            const int popup = unchecked((int)0x80C00000), noActivate = 0x08000000, appWindow = 0x40000;
            button = CreateWindowEx(noActivate | appWindow, "STATIC", "second", popup, -30000, -30000, 200, 100, main.Handle, 0, 0, 0);
            plain = CreateWindowEx(noActivate, "STATIC", "dialog", popup, -30000, -30000, 200, 100, main.Handle, 0, 0, 0);
        });

        Assert.Equal(button, WindowCommands.Target(0, _ => NativeWindowTracker.CommandTarget(button, 0, _ => false)));
        Assert.Equal(main.Handle, NativeWindowTracker.CommandTarget(plain, 0, _ => false));
        // An owned window that is no popup is its own "root owner" to Windows: what owns it is asked one by one (GW_OWNER).
        nint form = 0;
        main.Do(() => form = CreateWindowEx(0x08000000, "STATIC", "form", 0x00CF0000, -30000, -30000, 200, 100, main.Handle, 0, 0, 0));
        Assert.Equal((form, main.Handle), (GetAncestor(form, 3 /* GA_ROOTOWNER */), GetWindow(form, 4 /* GW_OWNER */)));
        // It has no menu, and its owner's menu is not meant.
        Assert.Equal(["MenuSearchNone"], new MenuSource(button).Find(">sav", default).Cast<MenuNote>().Select(row => row.Key));
    });

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint relation);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern nint CreateWindowEx(int extended, string type, string text, int style, int x, int y, int width, int height,
        nint parent, nint menu, nint instance, nint state);

    [Fact]
    public void WithOneDisplayThereIsNoNextOne()
    {
        using var desk = new Desk();
        desk.Do(WindowCommandId.NextDisplay);
        Assert.Equal(0, desk.Windows[1].Moves);
        Assert.Equal("WindowCommands_OneDisplay", Assert.Single(desk.Notes).Key);
    }

    /// <summary>Windows 3 to 6 beside the two: minimized, elevated, full screen and one without the maximize and minimize buttons.</summary>
    private static Desk Crowd()
    {
        var desk = new Desk();
        for (nint window = 3; window <= 6; window++)
        {
            desk.Windows.All[window] = new();
            desk.Open.Add(window);
        }
        desk.Windows[3].Traits = WindowTraits.Minimized;
        desk.Windows[4].Traits = WindowTraits.Elevated | WindowTraits.Hung;
        desk.Windows[5].Traits = WindowTraits.FullScreen;
        desk.Styles[6] = 0x00040000;
        desk.Windows.Front = 2;
        return desk;
    }

    [Fact]
    public void MaximizeAllTakesEveryOpenWindowThatCanBeAndKeepsTheOneInFront()
    {
        using var desk = Crowd();
        var start = desk.At(1);
        desk.Do(WindowCommandId.MaximizeAll, 2);
        Assert.Equal([1, 2], desk.Windows.All.Keys.Where(w => desk.Windows[w].Traits.HasFlag(WindowTraits.Maximized)).Order());
        Assert.Equal(("WindowCommands_SomeElevated", 1), Assert.Single(desk.Notes));
        Assert.Equal(2, desk.Windows.Front);

        desk.Do(WindowCommandId.Restore, 1);
        Assert.False(desk.Windows[1].Traits.HasFlag(WindowTraits.Maximized));
        Assert.Equal(start, desk.At(1));
    }

    /// <summary>The restore after a display change is told of a move made for the person, also of one made without Move.</summary>
    [Fact]
    public void TheDirectPutBacksSayThatThePersonMovedTheWindow()
    {
        using var desk = new Desk();
        List<nint> told = [];
        desk.Mover.ByPerson += told.Add;
        desk.Do(WindowCommandId.MaximizeAll);
        Assert.Equal([1, 2], told.Order());

        desk.Do(WindowCommandId.LeftHalf); // from maximized, so Restore maximizes it again, without Move
        told.Clear();
        desk.Do(WindowCommandId.Restore);
        Assert.Equal([1], told);
    }

    [Fact]
    public void MinimizeOthersLeavesTheOneInFrontAndWhatCannotBeMinimized()
    {
        using var desk = Crowd();
        desk.Do(WindowCommandId.MinimizeOthers, 2);
        Assert.Equal([1], desk.Minimized);
        Assert.Equal(("WindowCommands_SomeElevated", 1), Assert.Single(desk.Notes));
    }

    // ---- Quick Search ----

    private static List<WindowCommandId> Found(string query) => new WindowCommandSource().Find(query, default)
        .Cast<WindowResult>().Select(result => result.Command.Id).ToList();

    [Fact]
    public void QuickSearchFindsACommandByItsWordsInEveryBuiltInLanguage()
    {
        Assert.Equal([WindowCommandId.LeftHalf], Found("left half"));
        Assert.Equal([WindowCommandId.RightHalf], Found("sağ yarı"));
        Assert.Equal([WindowCommandId.Centre], Found("توسيط"));
        Assert.Equal([WindowCommandId.NextDisplay], Found("next monitor"));
        Assert.Equal(3, Found("third").Count); // the best three
        Assert.Empty(Found("x"));
        Assert.Empty(Found("qzx"));
    }

    [Fact]
    public void EveryCommandHasItsOwnEntry() =>
        Assert.Equal(Enum.GetValues<WindowCommandId>().Order(), WindowCommands.All.Select(command => command.Id).Order());

    [Fact]
    public void WithTheKeyboardOnTheDockACommandIsForTheWindowBeforeIt() => Sta.Run(() =>
    {
        using var program = new TestTarget();
        using var dock = new TestTarget();
        // Which window is in front is made up: ours, as it is while the dock or the island has the keyboard.
        nint InFront(nint behind) => NativeWindowTracker.CommandTarget(dock.Handle, behind, window => window == dock.Handle);

        Assert.Equal(program.Handle, WindowCommands.Target(program.Handle, InFront));
        Assert.Equal(0, WindowCommands.Target(0, InFront));
        Assert.Equal(0, WindowCommands.Target(0, _ => GetShellWindow())); // the desktop is never meant
    });

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetShellWindow();

    [Theory]
    [InlineData("Progman")]
    [InlineData("WorkerW")]
    [InlineData("Shell_TrayWnd")]
    [InlineData("Shell_SecondaryTrayWnd")]
    public void TheDesktopAndTheTaskbarAreNeverTheWindowOfACommand(string windowClass) => Assert.True(WindowCommands.IsShell(windowClass));
}
