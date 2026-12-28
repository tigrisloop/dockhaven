using System.Runtime.InteropServices;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Stands in for Windows: no real hook is installed, and made-up events are handed to the host's own callbacks.</summary>
internal sealed class FakeHooks : InputHooks.ISystem, IDisposable
{
    internal const int Keyboard = 13, Mouse = 14;
    private readonly nint _data = Marshal.AllocHGlobal(64);
    private readonly Dictionary<nint, int> _installed = [];
    private readonly Dictionary<int, InputHooks.HookProc> _procs = [];
    private nint _next;

    internal int Installs, Removes;
    internal Thread? Thread;
    internal Action? Wake;

    internal InputHooks Host { get; }

    internal FakeHooks() => Host = new InputHooks(this);

    internal bool Has(int type) => _installed.ContainsValue(type);

    public nint Install(int type, InputHooks.HookProc proc)
    {
        Thread = System.Threading.Thread.CurrentThread;
        Installs++;
        _procs[type] = proc;
        _installed[++_next] = type;
        return _next;
    }

    public void Remove(nint hook)
    {
        Removes++;
        Assert.True(_installed.Remove(hook), "removed a hook that was not installed");
    }

    public nint Next(int code, nint message, nint data) => 0;

    public IDisposable Watch(Action wake)
    {
        Wake = wake;
        return new Unwatch(this);
    }

    private sealed class Unwatch(FakeHooks owner) : IDisposable
    {
        public void Dispose() => owner.Wake = null;
    }

    /// <summary>A made-up key event through the installed keyboard callback; true when it was swallowed.</summary>
    internal bool Key(uint key, bool up = false, uint flags = 0, nuint extra = 0, uint scan = 0)
    {
        Marshal.WriteInt32(_data, 0, (int)key);
        Marshal.WriteInt32(_data, 4, (int)scan);
        Marshal.WriteInt32(_data, 8, (int)(flags | (up ? 0x80u : 0)));
        Marshal.WriteInt32(_data, 12, 0);
        Marshal.WriteIntPtr(_data, 16, (nint)extra);
        return Has(Keyboard) && _procs[Keyboard](0, up ? 0x101 : 0x100, _data) == 1;
    }

    /// <summary>A made-up mouse event through the installed mouse callback; true when it was swallowed.</summary>
    internal bool Point(uint message, int x = 0, int y = 0, uint data = 0, nuint extra = 0)
    {
        Marshal.WriteInt32(_data, 0, x);
        Marshal.WriteInt32(_data, 4, y);
        Marshal.WriteInt32(_data, 8, (int)data);
        Marshal.WriteInt32(_data, 12, 0);
        Marshal.WriteInt32(_data, 16, 0);
        Marshal.WriteIntPtr(_data, IntPtr.Size == 8 ? 24 : 20, (nint)extra);
        return Has(Mouse) && _procs[Mouse](0, (nint)message, _data) == 1;
    }

    public void Dispose() => Marshal.FreeHGlobal(_data);
}

public class InputHooksTests
{
    private const uint Move = 0x200, LeftDown = 0x201, LeftUp = 0x202, RightDown = 0x204, RightUp = 0x205, Wheel = 0x20A, XDown = 0x20B, XUp = 0x20C;

    [Fact]
    public void NoHookWithoutAUser_OneHookWithMany_GoneWithTheLast()
    {
        using var system = new FakeHooks();
        Assert.Equal(0, system.Installs);

        var first = system.Host.Keyboard(static (in HookKey _) => false);
        Assert.True(system.Has(FakeHooks.Keyboard));
        Assert.False(system.Has(FakeHooks.Mouse));
        var second = system.Host.Keyboard(static (in HookKey _) => false);
        Assert.Equal(1, system.Installs);

        first.Dispose();
        first.Dispose(); // twice is harmless
        Assert.True(system.Has(FakeHooks.Keyboard));
        second.Dispose();
        Assert.False(system.Has(FakeHooks.Keyboard));
        Assert.Equal(1, system.Removes);
    }

    [Fact]
    public void TheHooksLiveOnTheirOwnThread_WhichEndsWithTheLastUser()
    {
        using var system = new FakeHooks();
        var keys = system.Host.Keyboard(static (in HookKey _) => false);
        var mouse = system.Host.Mouse(static (in HookMouse _) => false);
        var thread = system.Thread!;
        Assert.NotEqual(Thread.CurrentThread.ManagedThreadId, thread.ManagedThreadId);
        Assert.True(thread.IsBackground);

        keys.Dispose();
        Assert.True(thread.IsAlive);
        mouse.Dispose();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)));

        using var again = system.Host.Keyboard(static (in HookKey _) => false);
        Assert.True(system.Has(FakeHooks.Keyboard));
    }

    [Fact]
    public void EveryUserSeesAKeyAnotherSwallowed()
    {
        using var system = new FakeHooks();
        var seen = new List<string>();
        using var before = system.Host.Keyboard((in HookKey key) => { seen.Add($"before {key.Vk}"); return false; });
        using var swallows = system.Host.Keyboard(static (in HookKey key) => key.Vk == 0x31);
        using var after = system.Host.Keyboard((in HookKey key) => { seen.Add($"after {key.Vk} {key.Up}"); return false; });

        Assert.True(system.Key(0x31));
        Assert.True(system.Key(0x31, up: true));
        Assert.False(system.Key(0x32));
        Assert.Equal(["before 49", "after 49 False", "before 49", "after 49 True", "before 50", "after 50 False"], seen);
    }

    [Fact]
    public void DockhavensOwnInputReachesNoUser()
    {
        using var system = new FakeHooks();
        var seen = 0;
        using var keys = system.Host.Keyboard((in HookKey _) => { seen++; return true; });
        using var mouse = system.Host.Mouse((in HookMouse _) => { seen++; return true; });

        Assert.False(system.Key(0x41, extra: WindowsStartKey.InputMarker));
        Assert.False(system.Point(LeftDown, extra: WindowsStartKey.InputMarker));
        Assert.Equal(0, seen);
    }

    [Fact]
    public void AMouseUserSeesThePointWheelAndButtons_AndCanSwallowTheWheel()
    {
        using var system = new FakeHooks();
        var seen = new List<HookMouse>();
        using var mouse = system.Host.Mouse((in HookMouse m) => { seen.Add(m); return m.Message == Wheel; });

        Assert.False(system.Point(Move, -12, 34));
        Assert.True(system.Point(Wheel, 5, 6, data: unchecked((uint)(-120 << 16))));
        Assert.Equal((Move, -12, 34), (seen[0].Message, seen[0].X, seen[0].Y));
        Assert.Equal(-120, seen[1].Wheel);
    }

    [Fact]
    public void ASwallowedButtonSwallowsItsDownAndItsUp()
    {
        using var system = new FakeHooks();
        // Asks only for the press; the host must take the release by itself.
        using var mouse = system.Host.Mouse(static (in HookMouse m) => m.Message is RightDown);

        Assert.True(system.Point(RightDown));
        Assert.False(system.Point(LeftDown));
        Assert.False(system.Point(LeftUp));
        Assert.True(system.Point(RightUp));
        Assert.False(system.Point(RightUp)); // no press was taken for this one
    }

    [Fact]
    public void AButtonWhosePressPassedCannotLoseItsRelease()
    {
        using var system = new FakeHooks();
        using var mouse = system.Host.Mouse(static (in HookMouse m) => m.Message is LeftUp or XUp);

        Assert.False(system.Point(LeftDown));
        Assert.False(system.Point(LeftUp));
        Assert.False(system.Point(XDown, data: 1 << 16));
        Assert.False(system.Point(XUp, data: 1 << 16));
    }

    [Fact]
    public void TheTwoSideButtonsAreKeptApart()
    {
        using var system = new FakeHooks();
        using var mouse = system.Host.Mouse(static (in HookMouse m) => m.Message == XDown && m.Data >> 16 == 1);

        Assert.True(system.Point(XDown, data: 1 << 16));
        Assert.False(system.Point(XDown, data: 2 << 16));
        Assert.False(system.Point(XUp, data: 2 << 16));
        Assert.True(system.Point(XUp, data: 1 << 16));
    }

    [Fact]
    public void AUserThatLeavesWhileItHoldsAButtonStillTakesTheRelease()
    {
        using var system = new FakeHooks();
        var mouse = system.Host.Mouse(static (in HookMouse m) => m.Message == LeftDown);
        var thread = system.Thread!;
        Assert.True(system.Point(LeftDown));

        mouse.Dispose();
        Assert.True(system.Has(FakeHooks.Mouse));
        Assert.True(system.Point(LeftUp));
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
        Assert.False(system.Has(FakeHooks.Mouse));
    }

    [Fact]
    public void WakingUpInstallsTheHooksAgain()
    {
        using var system = new FakeHooks();
        Assert.Null(system.Wake);
        var keys = system.Host.Keyboard(static (in HookKey _) => false);
        var mouse = system.Host.Mouse(static (in HookMouse _) => false);
        var thread = system.Thread!;

        system.Wake!();
        Assert.Equal(4, system.Installs);
        Assert.Equal(2, system.Removes);
        Assert.True(system.Has(FakeHooks.Keyboard) && system.Has(FakeHooks.Mouse));
        Assert.Same(thread, system.Thread);

        keys.Dispose();
        mouse.Dispose();
        Assert.Null(system.Wake); // nothing is listened to while no hook is there
    }

    [Fact]
    public void AUserThatThrowsNeitherSwallowsNorStopsTheOthers()
    {
        using var system = new FakeHooks();
        var seen = 0;
        using var broken = system.Host.Keyboard(static (in HookKey _) => throw new InvalidOperationException("made up"));
        using var fine = system.Host.Keyboard((in HookKey _) => { seen++; return false; });

        Assert.False(system.Key(0x41));
        Assert.Equal(1, seen);
    }

    [Fact]
    public void TenThousandEventsAllocateNothing()
    {
        using var system = new FakeHooks();
        var count = 0;
        using var keys = system.Host.Keyboard((in HookKey key) => { count++; return key.Vk == 0x20; });
        using var more = system.Host.Keyboard(static (in HookKey _) => false);
        using var mouse = system.Host.Mouse((in HookMouse m) => { count++; return m.Message is Wheel or RightDown; });
        Events(100); // the first calls compile
        var before = GC.GetAllocatedBytesForCurrentThread();
        Events(10_000);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(count > 10_000);

        void Events(int events)
        {
            for (var i = 0; i < events / 10; i++)
            {
                system.Key(0x41);
                system.Key(0x41, up: true);
                system.Key(0x20);
                system.Key(0x20, up: true);
                system.Point(Move, i, i);
                system.Point(Wheel, i, i, data: 120 << 16);
                system.Point(LeftDown, i, i);
                system.Point(LeftUp, i, i);
                system.Point(RightDown, i, i);
                system.Point(RightUp, i, i);
            }
        }
    }

    [Fact]
    public void ALeftButtonUserGetsPressAndReleaseQueued_AndSwallowsNothing() => Sta.Run(() =>
    {
        using var system = new FakeHooks();
        var seen = new List<string>();
        var dispatcher = Dispatcher.CurrentDispatcher;
        var queued = 0;
        dispatcher.Hooks.OperationPosted += (_, _) => queued++;
        using var clicks = system.Host.LeftButton(dispatcher, (x, y) => seen.Add($"down {x},{y}"), () => seen.Add("up"));

        Assert.False(system.Point(Move, 1, 2));
        Assert.False(system.Point(Wheel, data: 120 << 16));
        Assert.False(system.Point(RightDown));
        Assert.Equal(0, queued);
        Assert.False(system.Point(LeftDown, 40, 50));
        Assert.False(system.Point(LeftUp, 40, 50));
        Assert.Empty(seen); // nothing runs inside the hook
        dispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);
        Assert.Equal(["down 40,50", "up"], seen);
    });
}
