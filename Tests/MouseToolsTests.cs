using System.IO;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public sealed class MouseToolsTests : IDisposable
{
    private const uint Move = 0x200, LeftDown = 0x201, LeftUp = 0x202, RightDown = 0x204, RightUp = 0x205,
        MiddleDown = 0x207, MiddleUp = 0x208, Wheel = 0x20A, XDown = 0x20B, XUp = 0x20C;
    private const uint Back = 1u << 16, Forward = 2u << 16;
    private const uint Ctrl = 0xA2, RightAlt = 0xA5, LeftAlt = 0xA4, Shift = 0xA0, Win = 0x5B, A = 0x41, C = 0x43, E = 0x45, Tab = 0x09;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dockhaven-mouse-");
    private readonly FakeHooks _hooks = new();
    private readonly FakePointer _pointer = new();
    private readonly Queue<Action> _queued = new();
    private readonly List<string> _ran = [];
    private readonly List<(int X, int Y, bool Right)> _rings = [];
    private readonly List<Action> _timers = [];
    private Action<bool>? _changed;
    private Action? _switched;
    private bool _covered, _paused, _own, _toysFind, _toysHide, _compact;
    private int _focus, _dropped, _asked;
    private long _now = 10_000;
    private readonly MouseTools _tools;

    public MouseToolsTests()
    {
        _tools = new MouseTools(_hooks.Host, new CursorControl(_pointer, Path.Combine(_folder.FullName, CursorControl.JournalName)), new()
        {
            Queue = _queued.Enqueue,
            After = (_, action) => { _timers.Add(action); return new Cancel(() => _timers.Remove(action)); },
            Watch = changed => { _changed = changed; return new Cancel(() => _changed = null); },
            Switched = switched => { _switched = switched; return new Cancel(() => _switched = null); },
            Here = id => !_compact || id != "quicknote",
            Covered = () => _covered,
            Paused = () => _paused,
            OwnWindow = (_, _) => _own,
            TakeFocus = () => _focus++,
            Run = _ran.Add,
            Ring = (x, y, right) => _rings.Add((x, y, right)),
            DropRing = () => _dropped++,
            PowerToys = () => { _asked++; return (_toysFind, _toysHide); },
            Clock = () => _now
        });
    }

    private sealed class Cancel(Action cancel) : IDisposable { public void Dispose() => cancel(); }

    public void Dispose()
    {
        _tools.Dispose();
        _hooks.Dispose();
        _folder.Delete(true);
    }

    private void Run()
    {
        while (_queued.TryDequeue(out var action)) action();
    }

    private bool Press(uint key)
    {
        var swallowed = _hooks.Key(key);
        Run();
        return swallowed;
    }

    private void Release(uint key, int after = 30)
    {
        _now += after;
        Assert.False(_hooks.Key(key, up: true));
        Run();
    }

    private void Tap(uint key, int held = 30, int pause = 80)
    {
        _now += pause;
        Press(key);
        Release(key, held);
    }

    private bool Point(uint message, int x = 0, int y = 0, uint data = 0)
    {
        var swallowed = _hooks.Point(message, x, y, data);
        Run();
        return swallowed;
    }

    private void Shake()
    {
        for (var i = 0; i < 12; i++)
        {
            _now += 10;
            Assert.False(Point(Move, i % 2 * 300, 400));
        }
    }

    private bool Installed => _hooks.Has(FakeHooks.Mouse) || _hooks.Has(FakeHooks.Keyboard);

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public void WithNothingOnThereIsNoHookNoListenerAndNoPointerCall(bool? empty)
    {
        _tools.Apply(empty is null ? null : new MouseToolsSettings());
        Assert.False(Installed);
        Assert.Null(_changed);
        Assert.Empty(_pointer.Calls);
    }

    public static TheoryData<string, bool> Tools => new()
    {
        { "shake", false }, { "ctrl", true }, { "hide", true }, { "rings", false }, { "middle", false }, { "back", false }, { "forward", false }
    };

    private static MouseToolsSettings One(string tool) => tool switch
    {
        "shake" => new() { Shake = true },
        "ctrl" => new() { CtrlTwice = true },
        "hide" => new() { HideWhileTyping = true },
        "rings" => new() { ClickRings = true },
        "middle" => new() { Middle = "overview" },
        "back" => new() { Back = "quicksearch" },
        _ => new() { Forward = "showdesktop" }
    };

    [Theory]
    [MemberData(nameof(Tools))]
    public void EachToolHooksOnlyWhatItNeedsAndLetsGo(string tool, bool keyboard)
    {
        _tools.Apply(One(tool));
        Assert.True(_hooks.Has(FakeHooks.Mouse));
        Assert.Equal(keyboard, _hooks.Has(FakeHooks.Keyboard));
        _tools.Apply(new MouseToolsSettings());
        Assert.False(Installed);
        Assert.Null(_changed);
    }

    [Fact]
    public void OnlyAnAssignedButtonIsKeptAndItOpensItsAction()
    {
        _tools.Apply(new() { Middle = "overview" });
        foreach (var (down, up, data) in new[] { (LeftDown, LeftUp, 0u), (RightDown, RightUp, 0u), (XDown, XUp, Back), (XDown, XUp, Forward) })
        {
            Assert.False(Point(down, data: data));
            Assert.False(Point(up, data: data));
        }
        Assert.False(Point(Wheel, data: 120u << 16));
        Assert.False(Point(Move, 5, 5));
        Assert.Empty(_ran);
        Assert.Equal(0, _focus);

        Assert.True(_hooks.Point(MiddleDown));
        Assert.Equal(1, _focus); // inside the hook: only then may the window that opens take the keyboard
        Assert.Empty(_ran);      // and the action itself is not run there
        Run();
        Assert.True(Point(MiddleUp));
        Assert.Equal(["overview"], _ran);
    }

    [Fact]
    public void TheSideButtonsAreToldApart()
    {
        _tools.Apply(new() { Back = "quicksearch", Forward = "showdesktop" });
        Assert.True(Point(XDown, data: Forward));
        Assert.True(Point(XUp, data: Forward));
        Assert.True(Point(XDown, data: Back));
        Assert.True(Point(XUp, data: Back));
        Assert.False(Point(MiddleDown));
        Assert.Equal(["showdesktop", "quicksearch"], _ran);
    }

    [Fact]
    public void AClickOnDockhavenItselfPassesThrough()
    {
        _tools.Apply(new() { Middle = "overview" });
        _own = true;
        Assert.False(Point(MiddleDown));
        Assert.False(Point(MiddleUp));
        Assert.Empty(_ran);
    }

    [Fact]
    public void AShakeMakesThePointerLargeForAMoment()
    {
        _tools.Apply(new() { Shake = true });
        Shake();
        Assert.Equal(["enlarge 6"], _pointer.Calls);
        var shrink = Assert.Single(_timers);
        shrink();
        Assert.Equal(["enlarge 6", "reload"], _pointer.Calls);
        Assert.Empty(_timers);
    }

    [Fact]
    public void ShakingOnKeepsItLarge()
    {
        _tools.Apply(new() { Shake = true });
        Shake();
        var first = Assert.Single(_timers);
        Shake();
        Assert.Equal(["enlarge 6"], _pointer.Calls);
        Assert.NotSame(first, Assert.Single(_timers)); // the wait starts over
    }

    [Fact]
    public void ShakingWithAButtonHeldIsDrawing()
    {
        _tools.Apply(new() { Shake = true });
        Point(LeftDown);
        Shake();
        Assert.Empty(_pointer.Calls);
        Point(LeftUp);
        Shake();
        Assert.Equal(["enlarge 6"], _pointer.Calls);
    }

    [Fact]
    public void CtrlTwiceMakesThePointerLarge()
    {
        _tools.Apply(new() { CtrlTwice = true });
        Tap(Ctrl);
        Assert.Empty(_pointer.Calls);
        Tap(Ctrl);
        Assert.Equal(["enlarge 6"], _pointer.Calls);
    }

    [Theory]
    [InlineData("slow")]
    [InlineData("held")]
    [InlineData("copy")]
    [InlineData("letter between")]
    [InlineData("click")]
    [InlineData("wheel")]
    [InlineData("shift")]
    [InlineData("altgr")]
    public void CtrlUsedForSomethingElseDoesNot(string how)
    {
        _tools.Apply(new() { CtrlTwice = true });
        for (var i = 0; i < 2; i++)
            switch (how)
            {
                case "slow": Tap(Ctrl, pause: 700); break;
                case "held": Tap(Ctrl, held: 600); break;
                case "copy": Press(Ctrl); Tap(C); Release(Ctrl); break;
                case "letter between": Tap(Ctrl); Tap(A); break;
                case "click": Press(Ctrl); Point(LeftDown); Point(LeftUp); Release(Ctrl); break;
                case "wheel": Press(Ctrl); Point(Wheel, data: 120u << 16); Release(Ctrl); break;
                case "shift": Press(Shift); Tap(Ctrl); Release(Shift); break;
                case "altgr": Press(Ctrl); Press(RightAlt); Release(RightAlt); Release(Ctrl); break;
            }
        Assert.Empty(_pointer.Calls);
    }

    [Fact]
    public void HoldingCtrlRepeatsItAndIsStillOnePress()
    {
        _tools.Apply(new() { CtrlTwice = true });
        for (var i = 0; i < 30; i++)
        {
            _now += 30;
            Press(Ctrl);
        }
        Release(Ctrl);
        Tap(Ctrl);
        Assert.Empty(_pointer.Calls);
    }

    [Fact]
    public void TypingHidesThePointerAndTheMouseBringsItBack()
    {
        _tools.Apply(new() { HideWhileTyping = true });
        Point(Move, 10, 10);
        Assert.False(Press(A));
        Release(A);
        Press(C);
        Assert.Equal(["hide"], _pointer.Calls);
        Point(Move, 10, 10); // Windows reports a move without one when a window appears under the pointer
        Assert.Equal(["hide"], _pointer.Calls);
        Point(Move, 11, 10);
        Assert.Equal(["hide", "reload"], _pointer.Calls);
        Press(A);
        Point(LeftDown, 11, 10);
        Assert.Equal(["hide", "reload", "hide", "reload"], _pointer.Calls);
    }

    /// <summary>A busy thread gets hide, show and hide at once: the pointer that stays hidden must still follow the mouse.</summary>
    [Fact]
    public void TypingMovingAndTypingBeforeAnythingRanStillBringsThePointerBack()
    {
        _tools.Apply(new() { HideWhileTyping = true });
        _hooks.Key(A);
        _hooks.Point(Move, 5, 5);
        _hooks.Key(C);
        Run();
        Assert.Equal(["hide", "reload", "hide"], _pointer.Calls);
        Point(Move, 9, 9);
        Assert.Equal(["hide", "reload", "hide", "reload"], _pointer.Calls);
    }

    [Theory]
    [InlineData(Ctrl, C)]
    [InlineData(LeftAlt, Tab)]
    [InlineData(Win, E)]
    public void AShortcutIsNotTyping(uint modifier, uint key)
    {
        _tools.Apply(new() { HideWhileTyping = true });
        Press(modifier);
        Tap(key);
        Release(modifier);
        Assert.Empty(_pointer.Calls);
    }

    [Fact]
    public void ShiftAndAltGrTypeButModifiersAloneDoNot()
    {
        _tools.Apply(new() { HideWhileTyping = true });
        Tap(Shift);
        Tap(Ctrl);
        Tap(0x26); // an arrow
        Assert.Empty(_pointer.Calls);
        Press(Ctrl);
        Press(RightAlt);
        Tap(E);
        Assert.Equal(["hide"], _pointer.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFullScreenAppOrALockTakesTheHooksAwayAndPutsThePointerBack(bool fullScreen)
    {
        _tools.Apply(new() { HideWhileTyping = true, Middle = "overview", ClickRings = true });
        Tap(A);
        if (fullScreen) _covered = true;
        else _paused = true;
        _changed!(false);
        Assert.False(Installed);
        Assert.Equal(["hide", "reload"], _pointer.Calls);

        _covered = _paused = false;
        _changed!(false);
        Assert.True(Installed);
        Assert.True(Point(MiddleDown));
    }

    [Fact]
    public void NothingChangesThePointerWhenTheFullScreenIsSeenLate()
    {
        _tools.Apply(new() { HideWhileTyping = true });
        _covered = true; // no window event has said so yet
        Tap(A);
        Assert.Empty(_pointer.Calls);
        Assert.False(Installed);
    }

    /// <summary>A window run as administrator keeps the mouse from the hook: the pointer must not stay hidden over it.</summary>
    [Fact]
    public void AnotherWindowComingToTheFrontShowsAHiddenPointer()
    {
        _tools.Apply(new() { HideWhileTyping = true });
        Tap(A);
        _changed!(true);
        Assert.Equal(["hide", "reload"], _pointer.Calls);
        Tap(A);
        Assert.Equal(["hide", "reload", "hide"], _pointer.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SwitchingOffOrLeavingPutsThePointerBack(bool off)
    {
        _tools.Apply(new() { HideWhileTyping = true });
        Tap(A);
        if (off) _tools.Apply(new MouseToolsSettings());
        else _tools.Dispose();
        Assert.Equal(["hide", "reload"], _pointer.Calls);
        Assert.False(File.Exists(Path.Combine(_folder.FullName, CursorControl.JournalName)));
        Assert.False(Installed);
    }

    [Fact]
    public void PowerToysFindMyMouseAndCursorHideWin()
    {
        _toysFind = true;
        _tools.Apply(new() { Shake = true, CtrlTwice = true });
        Assert.False(Installed);
        _toysHide = true;
        _toysFind = false;
        _tools.Apply(new() { HideWhileTyping = true });
        Assert.False(Installed);
        _tools.Apply(new() { HideWhileTyping = true, Shake = true });
        Tap(A);
        Shake();
        Assert.Equal(["enlarge 6"], _pointer.Calls);
    }

    [Fact]
    public void AClickGetsARingWhereItIs()
    {
        _tools.Apply(new() { ClickRings = true });
        Assert.False(Point(LeftDown, 100, 200));
        Point(LeftUp, 100, 200);
        Assert.False(Point(RightDown, 300, 400));
        Point(Move, 1, 1);
        Assert.Equal([(100, 200, false), (300, 400, true)], _rings);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RingsSwitchedOffOrLeftLetGoOfTheRing(bool off)
    {
        _tools.Apply(new() { ClickRings = true });
        Assert.Equal(0, _dropped);
        if (off) _tools.Apply(new() { Shake = true });
        else _tools.Dispose();
        Assert.Equal(1, _dropped);
    }

    [Fact]
    public void AnOrdinaryEventAllocatesNothing()
    {
        _tools.Apply(new() { Shake = true, CtrlTwice = true, HideWhileTyping = true, ClickRings = true, Middle = "overview" });
        void Events()
        {
            for (var i = 0; i < 5_000; i++)
            {
                _now += 8; // a mouse reports about this often: all at one instant would be a shake
                _hooks.Point(Move, i % 700, 300);
                _hooks.Key(Shift, up: true);
            }
        }
        Events(); // once, so the code is compiled
        _queued.Clear();
        // .NET compiles hot code anew in the background, which can cost one round something: a round without any proves the rule.
        var least = long.MaxValue;
        for (var round = 0; round < 5 && least > 0; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            Events();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.Equal(0, least);
        Assert.Empty(_queued);
    }

    /// <summary>A game can take the whole screen without any window event: what a button or a click would do is asked about again.</summary>
    [Fact]
    public void AButtonInAFullScreenSeenLateDoesNothing()
    {
        _tools.Apply(new() { Back = "overview", ClickRings = true });
        _covered = true; // no window event has said so yet
        Point(XDown, data: Back); // this one may be lost to the game
        Assert.True(Point(XUp, data: Back)); // and with it its release, never half of it
        Assert.Empty(_ran);
        Assert.Empty(_rings);
        Assert.True(SpinWait.SpinUntil(() => !Installed, 2_000)); // after a swallowed release the hook goes on its own thread
        Assert.False(Point(XDown, data: Back));
    }

    [Fact]
    public void AClickInAFullScreenSeenLateGetsNoRing()
    {
        _tools.Apply(new() { ClickRings = true });
        _covered = true;
        Assert.False(Point(LeftDown));
        Assert.Empty(_rings);
        Assert.False(Installed);
    }

    /// <summary>A UAC prompt, Ctrl+Alt+Del or another user takes the mouse away from the hook: no pointer stays hidden there.</summary>
    [Fact]
    public void ASwitchOfDesktopOrSessionPutsThePointerBackAndForgetsHeldKeys()
    {
        _tools.Apply(new() { HideWhileTyping = true });
        Tap(A);
        Press(Ctrl); // its release goes to the other desktop
        _switched?.Invoke();
        Assert.Equal(["hide", "reload"], _pointer.Calls);
        Assert.True(Installed);
        Tap(A);
        Assert.Equal(["hide", "reload", "hide"], _pointer.Calls);
    }

    [Theory]
    [InlineData("shake", true)]
    [InlineData("ctrl", true)]
    [InlineData("hide", true)]
    [InlineData("rings", false)]
    [InlineData("middle", false)]
    public void DesktopSwitchesAreHeardOnlyWhileAToolChangesThePointer(string tool, bool heard)
    {
        _tools.Apply(One(tool));
        Assert.Equal(heard, _switched is not null);
        _tools.Apply(new MouseToolsSettings());
        Assert.Null(_switched);
        _tools.Apply(new() { Shake = true });
        _tools.Dispose();
        Assert.Null(_switched);
    }

    /// <summary>The dock can start before PowerToys: it is asked again before the pointer is changed, but not at every turn.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PowerToysStartedLaterWinsBeforeThePointerIsChanged(bool shake)
    {
        _tools.Apply(shake ? new() { Shake = true } : new MouseToolsSettings { HideWhileTyping = true });
        (_toysFind, _toysHide) = (true, true);
        _now += 5_000;
        if (shake) Shake();
        else Tap(A);
        Assert.Empty(_pointer.Calls);
        Assert.False(Installed);
    }

    [Fact]
    public void PowerToysIsAskedAtMostEveryFewSeconds()
    {
        _tools.Apply(new() { Shake = true, HideWhileTyping = true });
        for (var i = 0; i < 5; i++)
        {
            Tap(A);
            Shake();
        }
        Assert.Equal(1, _asked);
        _now += 5_000;
        Shake();
        Shake();
        Assert.Equal(2, _asked);
        Assert.Equal("enlarge 6", _pointer.Calls[^1]); // nothing changed, so the tools go on
    }

    /// <summary>Quick note needs the full dock: in the compact one the button stays Windows'.</summary>
    [Fact]
    public void AnActionThisDockCannotRunLeavesTheButtonToWindows()
    {
        _compact = true;
        _tools.Apply(new() { Middle = "quicknote", Back = "overview", ClickRings = true });
        Assert.False(Point(MiddleDown));
        Assert.False(Point(MiddleUp));
        Assert.Empty(_ran);
        Assert.Equal(0, _focus);
        Assert.Single(_rings);
        Assert.True(Point(XDown, data: Back));
        _compact = false;
        Assert.True(Point(MiddleDown));
        Assert.Equal(["overview", "quicknote"], _ran);
    }

    [Fact]
    public void AnActionThatIsNotInTheTableIsDropped()
    {
        var clean = new MouseToolsSettings { Middle = "format c:", Back = "", Forward = "lock" }.Clean();
        Assert.Null(clean.Middle);
        Assert.Null(clean.Back);
        Assert.Equal("lock", clean.Forward);
    }
}
