using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Dockhaven.Services;

/// <summary>One event of the low-level keyboard hook.</summary>
internal readonly record struct HookKey(uint Message, uint Vk, uint Scan, uint Flags, nuint Extra)
{
    internal bool Up => (Flags & 0x80) != 0;
}

/// <summary>One event of the low-level mouse hook: the point is in screen pixels.</summary>
internal readonly record struct HookMouse(uint Message, int X, int Y, uint Data)
{
    /// <summary>The turn of the wheel, for a wheel event.</summary>
    internal int Wheel => (short)(Data >> 16);
}

/// <summary>Sees every key and returns true to keep it from Windows.</summary>
internal delegate bool KeyUser(in HookKey key);

/// <summary>Sees every mouse event and returns true to keep it from Windows.</summary>
internal delegate bool MouseUser(in HookMouse mouse);

/// <summary>
/// The one low-level keyboard hook and the one low-level mouse hook of the app, on a thread of their own. Each is
/// installed with its first user and removed with its last; with no user there is no hook and no thread.
/// <para>
/// A user is called on the hook thread. It may only read memory: decide from what it already knows whether to
/// swallow the event, and queue the work to its own thread. No WindowFromPoint, no UI Automation, no WPF: Windows
/// silently drops a hook that is too slow (the reason the hooks are installed again after sleep and unlock).
/// </para>
/// Every user sees every event, also one another user swallows, and any one of them swallows it. Dockhaven's own
/// input (<see cref="WindowsStartKey.InputMarker"/>) reaches nobody. A swallowed button press takes its release
/// with it; a press that passed never loses its release.
/// </summary>
internal sealed class InputHooks
{
    private const int KeyboardLowLevel = 13, MouseLowLevel = 14;

    /// <summary>What the host asks Windows for (tests stand in for it, so they never hook the real input).</summary>
    internal interface ISystem
    {
        nint Install(int type, HookProc proc);
        void Remove(nint hook);
        nint Next(int code, nint message, nint data);
        /// <summary>Calls <paramref name="wake"/> after sleep and unlock until disposed.</summary>
        IDisposable Watch(Action wake);
    }

    internal delegate nint HookProc(int code, nint message, nint data);

    internal static InputHooks Shared { get; } = new(new Win32());

    private readonly ISystem _system;
    private readonly object _gate = new();
    private readonly HookProc _onKey, _onMouse; // kept alive while Windows holds them
    private volatile KeyUser[] _keys = [];
    private volatile MouseUser[] _mice = [];
    private Dispatcher? _thread;
    private IDisposable? _watch;
    private nint _keyboard, _mouse;
    private int _held; // the buttons whose press was swallowed (hook thread only)
    private bool _failed;

    internal InputHooks(ISystem system)
    {
        _system = system;
        _onKey = OnKey;
        _onMouse = OnMouse;
    }

    internal IDisposable Keyboard(KeyUser user)
    {
        lock (_gate) _keys = [.. _keys, user];
        Sync();
        return new Leaving(() =>
        {
            lock (_gate) _keys = [.. _keys.Where(other => other != user)];
            Sync();
        });
    }

    internal IDisposable Mouse(MouseUser user)
    {
        lock (_gate) _mice = [.. _mice, user];
        Sync();
        return new Leaving(() =>
        {
            lock (_gate) _mice = [.. _mice.Where(other => other != user)];
            Sync();
        });
    }

    /// <summary>
    /// Presses and releases of the left button, handed to <paramref name="dispatcher"/> in order and never swallowed:
    /// for what has to look at the window under the pointer.
    /// </summary>
    internal IDisposable LeftButton(Dispatcher dispatcher, Action<int, int> down, Action up)
    {
        return Mouse((in HookMouse mouse) =>
        {
            if (mouse.Message == 0x0201) Press(mouse.X, mouse.Y);
            else if (mouse.Message == 0x0202) dispatcher.BeginInvoke(up);
            return false;
        });

        // A method of its own, so only a press makes the closure.
        void Press(int x, int y) => dispatcher.BeginInvoke(() => down(x, y));
    }

    /// <summary>Brings the installed hooks in line with the users, on the hook thread, and waits until it is done.</summary>
    private void Sync(bool again = false)
    {
        Dispatcher thread;
        lock (_gate)
        {
            if (_thread is null)
            {
                if (_keys.Length == 0 && _mice.Length == 0) return;
                _thread = StartThread();
                _watch = _system.Watch(() => Sync(again: true));
            }
            thread = _thread;
        }
        if (thread.CheckAccess()) Apply(again);
        else thread.BeginInvoke(DispatcherPriority.Send, () => Apply(again)).Wait(TimeSpan.FromSeconds(2));
    }

    private static Dispatcher StartThread()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        new Thread(() =>
        {
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Dockhaven input hooks", Priority = ThreadPriority.AboveNormal }.Start();
        return ready.Task.GetAwaiter().GetResult();
    }

    private void Apply(bool again)
    {
        lock (_gate)
        {
            if (_thread is not { } thread || !thread.CheckAccess()) return; // that thread has ended meanwhile
            if (again)
            {
                _held = 0; // a release lost to the lock screen is not waited for
                Set(ref _keyboard, KeyboardLowLevel, _onKey, false);
                Set(ref _mouse, MouseLowLevel, _onMouse, false);
            }
            Set(ref _keyboard, KeyboardLowLevel, _onKey, _keys.Length > 0);
            // A held button keeps the hook until its release has been swallowed too.
            Set(ref _mouse, MouseLowLevel, _onMouse, _mice.Length > 0 || _held != 0);
            if (_keys.Length > 0 || _mice.Length > 0 || _held != 0) return;
            _watch?.Dispose();
            _watch = null;
            _thread = null;
            thread.BeginInvokeShutdown(DispatcherPriority.Background);
        }
    }

    private void Set(ref nint hook, int type, HookProc proc, bool wanted)
    {
        if (wanted == (hook != 0)) return;
        if (wanted) hook = _system.Install(type, proc);
        else
        {
            _system.Remove(hook);
            hook = 0;
        }
    }

    private nint OnKey(int code, nint message, nint data)
    {
        if (code != 0) return _system.Next(code, message, data);
        // KBDLLHOOKSTRUCT, read field by field: Marshal.PtrToStructure allocates, and this runs for every key.
        var extra = (nuint)Marshal.ReadIntPtr(data, 16);
        if (extra == WindowsStartKey.InputMarker) return _system.Next(code, message, data);
        var key = new HookKey((uint)message, (uint)Marshal.ReadInt32(data), (uint)Marshal.ReadInt32(data, 4), (uint)Marshal.ReadInt32(data, 8), extra);
        var swallow = false;
        foreach (var user in _keys)
        {
            try { swallow |= user(in key); }
            catch (Exception ex) { Failed(ex); } // an exception here would end the program
        }
        return swallow ? 1 : _system.Next(code, message, data);
    }

    private nint OnMouse(int code, nint message, nint data)
    {
        if (code != 0) return _system.Next(code, message, data);
        // MSLLHOOKSTRUCT: point, mouse data, flags, time, extra.
        if ((nuint)Marshal.ReadIntPtr(data, IntPtr.Size == 8 ? 24 : 20) == WindowsStartKey.InputMarker) return _system.Next(code, message, data);
        var mouse = new HookMouse((uint)message, Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4), (uint)Marshal.ReadInt32(data, 8));
        var swallow = false;
        foreach (var user in _mice)
        {
            try { swallow |= user(in mouse); }
            catch (Exception ex) { Failed(ex); }
        }

        var side = (int)(mouse.Data >> 16) & 3; // which side button, for the two X messages
        var (button, up) = mouse.Message switch
        {
            0x0201 => (1, false), 0x0202 => (1, true),
            0x0204 => (2, false), 0x0205 => (2, true),
            0x0207 => (4, false), 0x0208 => (4, true),
            0x020B => (4 << side, false), 0x020C => (4 << side, true),
            _ => (0, false)
        };
        if (button != 0)
        {
            var held = _held;
            if (up) swallow = (held & button) != 0; // the release goes where the press went, whatever a user says now
            _held = !up && swallow ? held | button : held & ~button;
            if (held != 0 && _held == 0 && _mice.Length == 0) _thread?.BeginInvoke(() => Apply(false));
        }
        return swallow ? 1 : _system.Next(code, message, data);
    }

    private void Failed(Exception ex)
    {
        if (_failed) return; // once: a broken user would otherwise write a line for every mouse move
        _failed = true;
        AppLog.Write($"Input hook user failed: {ex}");
    }

    private sealed class Leaving(Action leave) : IDisposable
    {
        private Action? _leave = leave;
        public void Dispose() => Interlocked.Exchange(ref _leave, null)?.Invoke();
    }

    private sealed class Win32 : ISystem
    {
        public nint Install(int type, HookProc proc)
        {
            var hook = SetWindowsHookExW(type, proc, GetModuleHandleW(null), 0);
            if (hook == 0) AppLog.Write($"{(type == KeyboardLowLevel ? "Keyboard" : "Mouse")} hook failed: {Marshal.GetLastWin32Error()}.");
            return hook;
        }

        public void Remove(nint hook) => UnhookWindowsHookEx(hook);

        public nint Next(int code, nint message, nint data) => CallNextHookEx(0, code, message, data);

        public IDisposable Watch(Action wake)
        {
            PowerModeChangedEventHandler power = (_, e) => { if (e.Mode == PowerModes.Resume) wake(); };
            SessionSwitchEventHandler session = (_, e) =>
            {
                if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect) wake();
            };
            SystemEvents.PowerModeChanged += power;
            SystemEvents.SessionSwitch += session;
            return new Leaving(() =>
            {
                SystemEvents.PowerModeChanged -= power;
                SystemEvents.SessionSwitch -= session;
            });
        }

        [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookExW(int type, HookProc proc, nint module, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
        [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
        [DllImport("kernel32.dll")] private static extern nint GetModuleHandleW(string? module);
    }
}
