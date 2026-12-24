using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Interop;
using System.Windows.Threading;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class WindowEventsTests
{
    /// <summary>Stands in for Windows: which hooks are set, and how to send an event through one of them.</summary>
    private sealed class Windows
    {
        internal readonly Dictionary<nint, (uint First, uint Last, WindowEvents.Callback Callback, uint Flags)> Hooks = [];
        internal readonly Dictionary<nint, nint> Parents = [];
        internal bool Refuse;
        private nint _next;

        internal WindowEvents Events() => new(
            (first, last, callback, flags) =>
            {
                if (Refuse) return 0;
                Hooks[++_next] = (first, last, callback, flags);
                return _next;
            },
            hook => Assert.True(Hooks.Remove(hook)),
            window => Parents.TryGetValue(window, out var parent) ? parent : window);

        internal void Send(uint kind, nint window, int objectId = 0, int childId = 0)
        {
            foreach (var (hook, set) in Hooks.ToArray())
                if (kind >= set.First && kind <= set.Last) set.Callback(hook, kind, window, objectId, childId, 0, 0);
        }
    }

    /// <summary>The real hooks, with a window that is never shown.</summary>
    [Fact]
    public void TheRealHooksDeliverAWindowsBirthAndEnd() => Sta.Run(() =>
    {
        var heard = new List<(uint, nint)>();
        var others = new List<nint>();
        using var own = WindowEvents.Shared.Listen(WindowEvents.Create, WindowEvents.Destroy, e => heard.Add((e.Kind, e.Window)), ownProcess: true);
        using var foreign = WindowEvents.Shared.Listen(WindowEvents.Create, WindowEvents.Destroy, e => others.Add(e.Window));
        Assert.NotNull(own);
        Assert.NotNull(foreign);

        nint parent, child;
        using (var top = new HwndSource(new HwndSourceParameters("events test") { WindowStyle = 0x00CF0000 /* overlapped, not shown */ }))
        using (var inside = new HwndSource(new HwndSourceParameters("child") { WindowStyle = 0x40000000 /* child */, ParentWindow = top.Handle }))
        {
            (parent, child) = (top.Handle, inside.Handle);
            // Events come in order: once a later window has been heard, the child's has been too, while the child still stood.
            using var later = new HwndSource(new HwndSourceParameters("later") { WindowStyle = 0x00CF0000 });
            Pump(() => heard.Contains((WindowEvents.Create, later.Handle)));
        }
        Pump(() => heard.Contains((WindowEvents.Destroy, parent)));

        Assert.Contains((WindowEvents.Create, parent), heard);
        Assert.Contains((WindowEvents.Destroy, parent), heard);
        Assert.DoesNotContain((WindowEvents.Create, child), heard);
        Assert.DoesNotContain(parent, others); // our own windows are left out unless asked for
    });

    private static void Pump(Func<bool> done)
    {
        for (var clock = Stopwatch.StartNew(); !done() && clock.Elapsed < TimeSpan.FromSeconds(5); Thread.Sleep(10))
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
        }
    }

    [Fact]
    public void ThereIsNoHookWithoutAListener()
    {
        var windows = new Windows();
        var events = windows.Events();
        Assert.Empty(windows.Hooks);

        var first = events.Listen(WindowEvents.Show, WindowEvents.Show, _ => { });
        var second = events.Listen(WindowEvents.Show, WindowEvents.Show, _ => { });
        Assert.Single(windows.Hooks); // one for the range, however many listen

        first!.Dispose();
        first.Dispose(); // twice is harmless, and does not remove the other listener
        Assert.Single(windows.Hooks);
        second!.Dispose();
        Assert.Empty(windows.Hooks);

        using var again = events.Listen(WindowEvents.Show, WindowEvents.Show, _ => { });
        Assert.Single(windows.Hooks);
    }

    [Fact]
    public void ARangeAndTheWishForOwnEventsEachHaveTheirOwnHook()
    {
        var windows = new Windows();
        var events = windows.Events();
        using var show = events.Listen(WindowEvents.Show, WindowEvents.Show, _ => { });
        using var wide = events.Listen(WindowEvents.Create, WindowEvents.Hide, _ => { });
        using var own = events.Listen(WindowEvents.Show, WindowEvents.Show, _ => { }, ownProcess: true);

        Assert.Equal([(WindowEvents.Show, 2u), (WindowEvents.Create, 2u), (WindowEvents.Show, 0u)],
            windows.Hooks.Values.Select(hook => (hook.First, hook.Flags)));
    }

    [Fact]
    public void ARefusedHookKeepsNothing()
    {
        var windows = new Windows { Refuse = true };
        var events = windows.Events();
        var heard = 0;
        Assert.Null(events.Listen(WindowEvents.Show, WindowEvents.Show, _ => heard++));

        windows.Refuse = false;
        using var next = events.Listen(WindowEvents.Show, WindowEvents.Show, _ => { });
        windows.Send(WindowEvents.Show, 5);
        Assert.Equal(0, heard); // the listener that got no hook is not kept for later
    }

    [Fact]
    public void ObjectEventsArriveForTopLevelWindowsOnly()
    {
        var windows = new Windows();
        windows.Parents[20] = 10; // 20 is a child of 10
        windows.Parents[30] = 0;  // 30 is gone already
        var heard = new List<(uint, nint)>();
        using var listener = windows.Events().Listen(WindowEvents.Create, WindowEvents.NameChange, e => heard.Add((e.Kind, e.Window)));

        windows.Send(WindowEvents.Show, 10);
        windows.Send(WindowEvents.Show, 20);
        windows.Send(WindowEvents.NameChange, 20);
        windows.Send(WindowEvents.Show, 0);
        windows.Send(WindowEvents.Show, 10, objectId: -9); // the pointer, a scroll bar
        windows.Send(WindowEvents.Show, 10, childId: 3);   // a part of a window
        windows.Send(WindowEvents.Show, 30);
        // A window on its way out, or one just made a child of another, still has to leave the lists.
        windows.Send(WindowEvents.Hide, 20);
        windows.Send(WindowEvents.Destroy, 20);

        Assert.Equal([(WindowEvents.Show, 10), (WindowEvents.Show, 30), (WindowEvents.Hide, 20), (WindowEvents.Destroy, 20)], heard);
    }

    [Fact]
    public void SystemEventsArriveAsTheyAre()
    {
        var windows = new Windows();
        windows.Parents[20] = 10;
        var heard = new List<WindowEvent>();
        using var listener = windows.Events().Listen(WindowEvents.Alert, WindowEvents.Foreground, heard.Add);

        windows.Send(WindowEvents.Alert, 20, objectId: -10, childId: 2);
        windows.Send(WindowEvents.Foreground, 0);

        Assert.Equal([new(WindowEvents.Alert, 20, -10, 2), new(WindowEvents.Foreground, 0, 0, 0)], heard);
    }

    [Fact]
    public void OneListenerCannotStopTheOthers()
    {
        var windows = new Windows();
        var events = windows.Events();
        var heard = new List<string>();
        IDisposable? second = null, third = null;
        using var failing = events.Listen(WindowEvents.Show, WindowEvents.Show, _ => throw new Win32Exception(5));
        second = events.Listen(WindowEvents.Show, WindowEvents.Show, _ => { heard.Add("second"); second!.Dispose(); third!.Dispose(); });
        third = events.Listen(WindowEvents.Show, WindowEvents.Show, _ => heard.Add("third"));
        using var fourth = events.Listen(WindowEvents.Show, WindowEvents.Show, _ => heard.Add("fourth"));

        windows.Send(WindowEvents.Show, 5);
        windows.Send(WindowEvents.Show, 5);

        Assert.Equal(["second", "fourth", "fourth"], heard);
    }
}
