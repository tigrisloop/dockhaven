using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Dockhaven.Services;

/// <summary>
/// "Click the wallpaper to show the desktop" on the real desktop. It exists only while the switch is on: the shared mouse hook
/// notes the first button, a worker looks at what was under the point, and window events are heard only while windows are aside.
/// </summary>
internal sealed class DesktopRevealHost : IRevealDesk, IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly DesktopReveal _reveal;
    private readonly IDisposable _mouse;
    private Task<bool>? _onWallpaper;
    private bool _stopped;

    internal DesktopRevealHost(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _reveal = new(WindowMover.Shared, new NativeWindows(), this, new RevealPictures(dispatcher), () => AnimationPolicy.Allowed);
        var clicks = new DesktopClicks(GetSystemMetrics(68 /* SM_CXDRAG */), GetSystemMetrics(69 /* SM_CYDRAG */),
            act => dispatcher.BeginInvoke(act), Pressed, Clicked);
        _mouse = InputHooks.Shared.Mouse(clicks.Hear);
    }

    /// <summary>The switch went off: the windows come back.</summary>
    internal void TurnOff()
    {
        _stopped = true;
        _mouse.Dispose();
        _reveal.Off();
    }

    internal void PutBackNow() => _reveal.PutBackNow();

    /// <summary>The program ends: the mover puts the windows back (or keeps them for the next start when Windows shuts down).</summary>
    public void Dispose()
    {
        _stopped = true;
        _mouse.Dispose();
        _reveal.Stop();
    }

    // What is under the point is asked at the press: a click on a menu item or a close button uncovers the desktop by the release.
    private void Pressed(int x, int y)
    {
        var video = LiveWallpaper.Covers(x, y);
        _onWallpaper = Task.Run(() => OnEmptyWallpaper(x, y, video));
    }

    private async void Clicked()
    {
        if (_onWallpaper is not { } check) return;
        _onWallpaper = null;
        try
        {
            // An Explorer that does not answer: a late slide would be a surprise.
            if (await check.WaitAsync(TimeSpan.FromSeconds(1)) && !_stopped) _reveal.Toggle();
        }
        catch (Exception ex) when (ex is TimeoutException || App.IsRecoverable(ex)) { AppLog.Write("Wallpaper click: " + ex.Message); }
    }

    private static bool OnEmptyWallpaper(int x, int y, bool video)
    {
        var at = WindowFromPoint(new(x, y));
        if (at == 0) return false;
        var menu = new GuiThread { Size = Marshal.SizeOf<GuiThread>() };
        // A click that closes an open menu does only that. 0: the thread in front.
        var menuOpen = GetGUIThreadInfo(0, ref menu) && (menu.Flags & (0x4 | 0x8 | 0x10 /* menu, system menu, pop-up menu mode */)) != 0;
        // The icons are a list view that fills the desktop: without it under the point they are hidden.
        return DesktopReveal.EmptyWallpaper(ClassOf(GetAncestor(at, 2 /* GA_ROOT */)), menuOpen, video, ClassOf(at) == "SysListView32",
            () => IconUnder(x, y));
    }

    /// <summary>Asks UI Automation, which needs no memory inside Explorer. Null when it cannot say.</summary>
    private static bool? IconUnder(int x, int y)
    {
        try
        {
            var element = AutomationElement.FromPoint(new System.Windows.Point(x, y));
            return element.Current.ControlType == ControlType.ListItem
                || TreeWalker.ControlViewWalker.GetParent(element)?.Current.ControlType == ControlType.ListItem;
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException or ArgumentException or TimeoutException)
        {
            AppLog.Write("Wallpaper click, icon under the pointer: " + ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Of Dockhaven's own windows, one with a taskbar button, as the app switcher lists them: not the dock, its menus and
    /// stacks, the widgets, the island or the strips.
    /// </summary>
    internal static bool InAltTab(nint window) => HwndSource.FromHwnd(window)?.RootVisual is System.Windows.Window { ShowInTaskbar: true };

    private static bool IsOwn(nint window) => GetWindowThreadProcessId(window, out var process) != 0 && process == (uint)Environment.ProcessId;

    public IReadOnlyList<nint> Windows()
    {
        var found = new List<nint>();
        EnumWindows((window, _) =>
        {
            if (IsAppWindow(window) && !IsIconic(window) && Displays.Bounds(window) is { Width: > 1, Height: > 1 }) found.Add(window);
            return true;
        }, 0); // Windows lists them from the top down
        return found;
    }

    public IReadOnlyList<RevealScreen> Screens()
    {
        var screens = new List<RevealScreen>();
        foreach (var display in Displays.Read())
            if (Displays.TryGetAreas(display.Handle, out var bounds, out var work))
                screens.Add(new(bounds, work, (int)Math.Round(24 * Displays.MonitorDpi(display, 0) / 96d)));
        return screens;
    }

    public void Restack(IReadOnlyList<nint> topFirst)
    {
        // Each below the one before it, without moving or activating. Always-on-top windows among themselves, so that none of
        // them loses that and no other gains it.
        nint above = 0, aboveOnTop = 0;
        foreach (var window in topFirst)
        {
            ref var previous = ref (GetWindowLong(window, -20 /* GWL_EXSTYLE */) & 0x8 /* WS_EX_TOPMOST */) != 0 ? ref aboveOnTop : ref above;
            if (previous != 0) SetWindowPos(window, previous, 0, 0, 0, 0, 0x4013 /* posted; no move, size or activation */);
            previous = window;
        }
    }

    public IDisposable Watch(DesktopReveal reveal)
    {
        var events = WindowEvents.Shared;
        var switched = events.Listen(WindowEvents.Foreground, WindowEvents.Foreground, e =>
        {
            // The taskbar, Start and the Alt+Tab list are not a window the person has switched to.
            if (e.Window == GetForegroundWindow() && IsAppWindow(e.Window) && (!IsOwn(e.Window) || InAltTab(e.Window)))
                reveal.SwitchedTo(e.Window);
        }, ownProcess: true); // Settings and Dockhaven's other real windows are switched to like any program's
        var minimized = events.Listen(WindowEvents.MinimizeStart, WindowEvents.MinimizeStart, e => reveal.Gone(e.Window));
        var gone = events.Listen(WindowEvents.Destroy, WindowEvents.Hide, e =>
        {
            if (e.Kind != WindowEvents.Show) reveal.Gone(e.Window);
        });
        EventHandler displays = (_, _) => reveal.DisplaysChanged();
        // Asked before the session ends: afterwards the programs are gone, and some will have saved the place at the edge.
        SessionEndingEventHandler ending = (_, _) => reveal.PutBackNow();
        Action paused = () => _dispatcher.BeginInvoke(() =>
        {
            if (SessionPause.Paused) reveal.BringBack(animate: false); // locked, or the display is off
        });
        SystemEvents.DisplaySettingsChanged += displays;
        SessionPause.Changed += paused;
        SystemEvents.SessionEnding += ending;
        return new Leaving(() =>
        {
            switched?.Dispose();
            minimized?.Dispose();
            gone?.Dispose();
            SystemEvents.DisplaySettingsChanged -= displays;
            SessionPause.Changed -= paused;
            SystemEvents.SessionEnding -= ending;
        });
    }

    private static bool IsAppWindow(nint window) =>
        IsWindowVisible(window) && DesktopReveal.IsAppWindow(GetWindowLong(window, -20 /* GWL_EXSTYLE */), ClassOf(window));

    private static string ClassOf(nint window)
    {
        var name = new StringBuilder(64);
        return GetClassName(window, name, name.Capacity) > 0 ? name.ToString() : "";
    }

    private sealed class Leaving(Action leave) : IDisposable
    {
        private Action? _leave = leave;
        public void Dispose() => Interlocked.Exchange(ref _leave, null)?.Invoke();
    }

    private delegate bool WindowCallback(nint window, nint data);
    [StructLayout(LayoutKind.Sequential)] private readonly record struct NativePoint(int X, int Y);
    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThread { public int Size, Flags; public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret; public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThread info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int capacity);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
