using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Threading;
using Dockhaven.Models;
using Microsoft.Win32;

namespace Dockhaven.Services;

/// <summary>
/// The mouse tools: a large pointer after a shake or two taps of Ctrl, a hidden pointer while typing, a ring where a
/// click lands, and an action of the shortcut table on the middle, back and forward buttons. It listens through
/// <see cref="InputHooks"/> only while a tool is on and neither a full-screen app nor a lock is in the way. Made and
/// used on one thread; what the hook sees is queued to it.
/// </summary>
internal sealed class MouseTools(InputHooks hooks, CursorControl pointer, MouseTools.World world) : IDisposable
{
    /// <summary>What the tools need from outside (tests stand in for all of it).</summary>
    internal sealed record World
    {
        /// <summary>Runs something later on the tools' own thread. Called from the hook thread.</summary>
        public required Action<Action> Queue { get; init; }
        public required Func<TimeSpan, Action, IDisposable> After { get; init; }
        /// <summary>Calls back on the tools' own thread until disposed: true when another window came to the front,
        /// false when the front one changed or the session was locked or unlocked.</summary>
        public required Func<Action<bool>, IDisposable> Watch { get; init; }
        /// <summary>Calls back on the tools' own thread until disposed when another desktop or session takes over, and when it comes back.</summary>
        public required Func<Action, IDisposable> Switched { get; init; }
        /// <summary>Whether this dock can run the action. Called from the hook thread.</summary>
        public required Func<string, bool> Here { get; init; }
        /// <summary>A game, a video or a presentation owns the screen.</summary>
        public required Func<bool> Covered { get; init; }
        public required Func<bool> Paused { get; init; }
        /// <summary>Is Dockhaven's own window under this point? Called from the hook thread.</summary>
        public required Func<int, int, bool> OwnWindow { get; init; }
        /// <summary>Called from inside the hook, so that what the button opens may take the keyboard.</summary>
        public required Action TakeFocus { get; init; }
        public required Action<string> Run { get; init; }
        /// <summary>A ring at this point; true for the right button.</summary>
        public required Action<int, int, bool> Ring { get; init; }
        /// <summary>No ring is wanted any more.</summary>
        public required Action DropRing { get; init; }
        /// <summary>Whether PowerToys' Find My Mouse and CursorHide are on.</summary>
        public required Func<(bool Find, bool Hide)> PowerToys { get; init; }
        public required Func<long> Clock { get; init; }
    }

    /// <summary>What is on, after PowerToys had its say. Compared by value: the same tools keep their hooks.</summary>
    private readonly record struct Tools(bool Shake, bool CtrlTwice, bool Hide, bool Rings, string? Middle, string? Back, string? Forward)
    {
        internal bool ChangesPointer => Shake || CtrlTwice || Hide;
        internal bool Any => ChangesPointer || Rings || Middle is not null || Back is not null || Forward is not null;
    }

    private static readonly TimeSpan LargeFor = TimeSpan.FromSeconds(1.2);
    private const long AskPowerToysAfterMs = 5_000;

    private MouseToolsSettings _settings = new();
    private long _asked;
    private Tools _on;
    private Listener? _listener;
    private IDisposable? _watching, _switching, _shrink;
    private bool _disposed;

    /// <summary>Takes the settings as they are now; a missing record switches everything off.</summary>
    internal void Apply(MouseToolsSettings? settings)
    {
        if (_disposed) return;
        var s = _settings = (settings ?? new()).Clean();
        var tools = new Tools(s.Shake, s.CtrlTwice, s.HideWhileTyping, s.ClickRings, s.Middle, s.Back, s.Forward);
        if (tools.Any)
        {
            var (find, hide) = world.PowerToys();
            _asked = world.Clock();
            tools = tools with { Shake = tools.Shake && !find, CtrlTwice = tools.CtrlTwice && !find, Hide = tools.Hide && !hide };
        }
        var changed = tools != _on;
        if (_on.Rings && !tools.Rings) world.DropRing();
        _on = tools;
        if (_on.Any) _watching ??= world.Watch(Changed);
        else
        {
            _watching?.Dispose();
            _watching = null;
        }
        Update(changed);
        if (_on.ChangesPointer) _switching ??= world.Switched(Switched);
        else
        {
            _switching?.Dispose();
            _switching = null;
            pointer.Release();
        }
    }

    /// <summary>Hooks what is wanted right now.</summary>
    private void Update(bool anew = false)
    {
        var wanted = _on.Any && !world.Paused() && !world.Covered();
        if (!anew && wanted == (_listener is not null)) return;
        _listener?.Dispose();
        _listener = null;
        Calm();
        if (wanted) _listener = new Listener(this, _on, hooks);
    }

    private void Changed(bool newWindow)
    {
        if (_disposed) return;
        // A window run as administrator keeps the mouse from the hook: the pointer must not stay hidden over it.
        if (newWindow && pointer.Hidden) Show();
        Update();
    }

    // Another desktop or session: the pointer comes back, and the listener is made anew, since a release of a key or a button may be lost there.
    private void Switched()
    {
        if (!_disposed) Update(anew: true);
    }

    /// <summary>The pointer as the person has it.</summary>
    private void Calm()
    {
        _shrink?.Dispose();
        _shrink = null;
        pointer.Restore();
    }

    /// <summary>A window can become full screen without saying so: asked again before the pointer is touched.</summary>
    private bool Still(Listener listener)
    {
        if (listener != _listener) return false;
        if (!world.Covered()) return true;
        Update();
        return false;
    }

    // PowerToys can start after the dock: asked again before the pointer is changed, off the hook and not at every turn.
    private bool MayChange(Listener listener)
    {
        if (world.Clock() - _asked >= AskPowerToysAfterMs) Apply(_settings);
        return Still(listener);
    }

    private void Grow(Listener listener)
    {
        if (!MayChange(listener)) return;
        listener.Hidden = false;
        pointer.Grow();
        _shrink?.Dispose();
        _shrink = world.After(LargeFor, () =>
        {
            _shrink?.Dispose();
            _shrink = null;
            if (pointer.Large) pointer.Restore();
        });
    }

    private void Hide(Listener listener)
    {
        if (!MayChange(listener)) return;
        listener.Hidden = true; // a show queued before this one has cleared it: the next move must still be heard
        pointer.Hide();
    }

    private void Show()
    {
        if (_listener is { } listener) listener.Hidden = false;
        if (pointer.Hidden) pointer.Restore();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _watching?.Dispose();
        _watching = null;
        _switching?.Dispose();
        _switching = null;
        _listener?.Dispose();
        _listener = null;
        Calm();
        pointer.Release();
        if (_on.Rings) world.DropRing();
    }

    // One key press that types nothing, made once. Windows lets a program bring a window to the front when the last
    // input was its own, and the hook of this program ignores what carries its mark.
    private static readonly WindowsStartKey.Input[] Mask = [WindowsStartKey.Key(0xE8), WindowsStartKey.Key(0xE8, WindowsStartKey.KeyUp)];

    /// <summary>The tools of the running dock, on its own thread.</summary>
    internal static MouseTools Create(Dispatcher dispatcher)
    {
        MouseHighlightOverlay? ring = null;
        return new(InputHooks.Shared, CursorControl.Create(), new()
        {
            Queue = action => dispatcher.BeginInvoke(DispatcherPriority.Input, action),
            After = (time, action) =>
            {
                var timer = new DispatcherTimer(time, DispatcherPriority.Background, (_, _) => action(), dispatcher);
                return new Leaving(timer.Stop);
            },
            Watch = changed => WatchWindows(dispatcher, changed),
            Switched = switched => WatchSwitches(dispatcher, switched, WindowEvents.Shared),
            Here = InThisDock(() => (System.Windows.Application.Current as App)?.FeatureDock is not null),
            Covered = FullScreen.AppInFront,
            Paused = () => SessionPause.Paused,
            OwnWindow = IsOwnWindowAt,
            TakeFocus = () => WindowsStartKey.Send(Mask),
            Run = id =>
            {
                try { ShortcutActions.Run(id); }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or COMException) { AppLog.Write("Mouse button " + id + ": " + ex.Message); }
            },
            Ring = (x, y, right) => (ring ??= new()).Show(x, y, right ? Colors.DodgerBlue : Colors.Orange),
            DropRing = () =>
            {
                ring?.Dispose();
                ring = null;
            },
            PowerToys = () => Services.PowerToys.MouseTools(),
            Clock = () => Environment.TickCount64
        });
    }

    /// <summary>
    /// A UAC prompt or Ctrl+Alt+Del is on a desktop of its own, and another user or a remote connection takes the session:
    /// the hook hears nothing there, and the events of <see cref="WatchWindows"/> do not say so.
    /// </summary>
    internal static IDisposable WatchSwitches(Dispatcher dispatcher, Action switched, WindowEvents events)
    {
        const uint DesktopSwitch = 0x0020; // EVENT_SYSTEM_DESKTOPSWITCH
        var done = false;
        var desktop = events.Listen(DesktopSwitch, DesktopSwitch, _ => switched(), ownProcess: true);
        void Session(object sender, SessionSwitchEventArgs e) => dispatcher.BeginInvoke(() => { if (!done) switched(); }); // raised on another thread
        SystemEvents.SessionSwitch += Session;
        return new Leaving(() =>
        {
            done = true;
            desktop?.Dispose();
            SystemEvents.SessionSwitch -= Session;
        });
    }

    /// <summary>The compact dock cannot run some actions of the table. The answer is made for the hook: it allocates nothing.</summary>
    internal static Func<string, bool> InThisDock(Func<bool> fullDock)
    {
        var needFull = ShortcutActions.All.Where(action => action.FullDockOnly).Select(action => action.Id).ToHashSet();
        return id => !needFull.Contains(id) || fullDock();
    }

    private static IDisposable WatchWindows(Dispatcher dispatcher, Action<bool> changed)
    {
        var waiting = false;
        var done = false;
        void Look()
        {
            if (waiting || done) return;
            waiting = true;
            dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                waiting = false;
                if (!done) changed(false);
            });
        }
        var front = WindowEvents.Shared.Listen(WindowEvents.Foreground, WindowEvents.Foreground, _ =>
        {
            changed(true);
            Look(); // Windows can be a moment late in calling a new window full screen
        }, ownProcess: true);
        // A video or a game can take the whole screen without another window coming to the front.
        var resized = WindowEvents.Shared.Listen(WindowEvents.StateChange, WindowEvents.LocationChange, e =>
        {
            if (e.Window == GetForegroundWindow()) Look();
        });
        void Locked() => dispatcher.BeginInvoke(Look); // raised on another thread
        SessionPause.Changed += Locked;
        return new Leaving(() =>
        {
            done = true;
            front?.Dispose();
            resized?.Dispose();
            SessionPause.Changed -= Locked;
        });
    }

    private sealed class Leaving(Action leave) : IDisposable
    {
        private Action? _leave = leave;
        public void Dispose() => Interlocked.Exchange(ref _leave, null)?.Invoke();
    }

    /// <summary>
    /// The hooks of one set of tools. Everything but <see cref="Hidden"/> belongs to the hook thread. An event that
    /// changes nothing allocates nothing: what is queued was made here, or is made in a method of its own.
    /// </summary>
    private sealed class Listener : IDisposable
    {
        private const int Move = 0x200, LeftDown = 0x201, RightDown = 0x204, MiddleDown = 0x207, Wheel = 0x20A, XDown = 0x20B, SideWheel = 0x20E;
        private const int TapMs = 400, BetweenMs = 500;
        private const int LeftCtrl = 1, RightCtrl = 2, LeftAlt = 4, AltGr = 8, WindowsKey = 16, ShiftKey = 32;

        private readonly MouseTools _tools;
        private readonly Tools _on;
        private readonly ShakeDetector? _shake;
        private readonly Action _grow, _hide, _show;
        private readonly Action? _middle, _back, _forward;
        private readonly IDisposable _mouse;
        private readonly IDisposable? _keys;

        internal volatile bool Hidden;
        private int _x, _y, _buttons, _modifiers;
        private long _ctrlSince = -1, _lastTap = -1;
        private bool _spoiled;

        internal Listener(MouseTools tools, Tools on, InputHooks hooks)
        {
            (_tools, _on) = (tools, on);
            _shake = on.Shake ? new ShakeDetector() : null;
            _grow = () => tools.Grow(this);
            _hide = () => tools.Hide(this);
            _show = tools.Show;
            (_middle, _back, _forward) = (Runs(on.Middle), Runs(on.Back), Runs(on.Forward));
            _mouse = hooks.Mouse(OnMouse);
            if (on.CtrlTwice || on.Hide) _keys = hooks.Keyboard(OnKey);
        }

        // A button and a click ask about a full screen again too: no window event may have said so.
        private Action? Runs(string? id) => id is null ? null : () => { if (_tools.Still(this)) _tools.Run(id); };

        public void Dispose()
        {
            _keys?.Dispose();
            _mouse.Dispose();
        }

        private bool OnMouse(in HookMouse mouse)
        {
            var message = (int)mouse.Message;
            if (message == Move)
            {
                // Windows reports a move without one when a window appears under the pointer.
                if (Hidden && (mouse.X != _x || mouse.Y != _y)) Back();
                (_x, _y) = (mouse.X, mouse.Y);
                if (_shake is not null && _buttons == 0 && _shake.Add(_x, _y, _tools.Now)) _tools.Queue(_grow);
                return false;
            }

            (_x, _y) = (mouse.X, mouse.Y);
            var side = (int)(mouse.Data >> 16) & 3; // which side button, for the two X messages
            var button = message switch
            {
                LeftDown or LeftDown + 1 => 1,
                RightDown or RightDown + 1 => 2,
                MiddleDown or MiddleDown + 1 => 4,
                XDown or XDown + 1 => 4 << side,
                _ => 0
            };
            var down = button != 0 && message is LeftDown or RightDown or MiddleDown or XDown;
            if (button != 0) _buttons = down ? _buttons | button : _buttons & ~button;
            if (!down && message is not (Wheel or SideWheel)) return false;

            if (Hidden) Back();
            _spoiled = true; // Ctrl and a click or a turn of the wheel is not a tap
            _lastTap = -1;
            _shake?.Reset();
            if (!down) return false;
            if (_on.Rings) Ring(mouse.X, mouse.Y, message == RightDown);

            var (id, run) = message == MiddleDown ? (_on.Middle, _middle)
                : message == XDown && side == 1 ? (_on.Back, _back)
                : message == XDown && side == 2 ? (_on.Forward, _forward)
                : default;
            if (run is null || !_tools.Here(id!) || _tools.OwnWindow(mouse.X, mouse.Y)) return false;
            _tools.TakeFocus();
            _tools.Queue(run);
            return true; // the host keeps the release too
        }

        private void Back()
        {
            Hidden = false;
            _tools.Queue(_show);
        }

        // A method of its own, so that only a click makes the closure.
        private void Ring(int x, int y, bool right) => _tools.Queue(() => { if (_tools.Still(this)) _tools.DrawRing(x, y, right); });

        private bool OnKey(in HookKey key)
        {
            var modifier = key.Vk switch
            {
                0xA2 or 0x11 => LeftCtrl, 0xA3 => RightCtrl, 0xA4 or 0x12 => LeftAlt, 0xA5 => AltGr,
                0x5B or 0x5C => WindowsKey, 0xA0 or 0xA1 or 0x10 => ShiftKey, _ => 0
            };
            var ctrl = modifier is LeftCtrl or RightCtrl;
            if (_on.CtrlTwice) Taps(ctrl, key.Up);
            if (modifier != 0) _modifiers = key.Up ? _modifiers & ~modifier : _modifiers | modifier;
            else if (_on.Hide && !key.Up && !Hidden && Types(key.Vk) && !Shortcut())
            {
                Hidden = true;
                _tools.Queue(_hide);
            }
            return false; // a key is never kept
        }

        // Two short presses of Ctrl with nothing else in between, not held and not used with another key.
        private void Taps(bool ctrl, bool up)
        {
            if (!ctrl)
            {
                if (!up) (_spoiled, _lastTap) = (true, -1);
                return;
            }
            var now = _tools.Now;
            if (!up)
            {
                if (_ctrlSince < 0) (_ctrlSince, _spoiled) = (now, (_modifiers & ~(LeftCtrl | RightCtrl)) != 0); // held, it repeats
                return;
            }
            var tap = _ctrlSince >= 0 && !_spoiled && now - _ctrlSince <= TapMs;
            _ctrlSince = -1;
            if (!tap) _lastTap = -1;
            else if (_lastTap >= 0 && now - _lastTap <= BetweenMs)
            {
                _lastTap = -1;
                _tools.Queue(_grow);
            }
            else _lastTap = now;
        }

        // AltGr arrives as left Ctrl and right Alt, and types.
        private bool Shortcut() => (_modifiers & (LeftAlt | WindowsKey)) != 0 || (_modifiers & (LeftCtrl | RightCtrl)) != 0 && (_modifiers & AltGr) == 0;

        // Keys that put something into a text: letters, digits, the number pad, punctuation, space, Enter, Tab,
        // Backspace, and what an input method or an on-screen keyboard sends.
        private static bool Types(uint vk) => vk is 0x08 or 0x09 or 0x0D or 0x20 or >= 0x30 and <= 0x5A or >= 0x60 and <= 0x6F
            or >= 0xBA and <= 0xC0 or >= 0xDB and <= 0xE2 or 0xE5 or 0xE7;
    }

    private delegate bool WindowCallback(nint window, nint data);
    private static readonly WindowCallback EachWindow = Meets; // made once: it is used inside the hook
    [ThreadStatic] private static int _atX, _atY;
    [ThreadStatic] private static bool _atOwn;

    /// <summary>
    /// Is the window a click here would reach one of this program's? Windows are walked from the top down, leaving out
    /// hidden, cloaked and click-through ones. It only reads, nothing is sent to a window, so it is quick enough for a
    /// press inside the hook.
    /// </summary>
    internal static bool IsOwnWindowAt(int x, int y)
    {
        (_atX, _atY, _atOwn) = (x, y, false);
        EnumWindows(EachWindow, 0);
        return _atOwn;
    }

    private static bool Meets(nint window, nint data)
    {
        if (!IsWindowVisible(window) || !GetWindowRect(window, out var box)
            || _atX < box.Left || _atX >= box.Right || _atY < box.Top || _atY >= box.Bottom) return true;
        if ((GetWindowLong(window, -20) & 0x20 /* WS_EX_TRANSPARENT */) != 0) return true;
        if (DwmGetWindowAttribute(window, 14 /* DWMWA_CLOAKED */, out var cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
        GetWindowThreadProcessId(window, out var process);
        _atOwn = process == (uint)Environment.ProcessId;
        return false;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(nint window, out Box box);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);

    private long Now => world.Clock();
    private void Queue(Action action) => world.Queue(action);
    private bool OwnWindow(int x, int y) => world.OwnWindow(x, y);
    private bool Here(string id) => world.Here(id);
    private void TakeFocus() => world.TakeFocus();
    private void Run(string id) => world.Run(id);
    private void DrawRing(int x, int y, bool right) => world.Ring(x, y, right);
}
