using System.Runtime.InteropServices;
using System.Windows;

namespace Dockhaven.Services;

internal static partial class ScrollCapture
{
    /// <summary>Watch only during this request. Windows can deliver a quick Esc or focus change between samples.</summary>
    internal static async Task<ScrollResult> CaptureAsync(ScreenCapture.WindowTarget target)
    {
        int cancelled = 0, focus = 0;
        using var keyboard = InputHooks.Shared.Keyboard((in HookKey key) =>
        {
            if (key.Vk == 0x1B && !key.Up) Volatile.Write(ref cancelled, 1);
            return false;
        });
        using var foreground = WindowEvents.Shared.Listen(WindowEvents.Foreground, WindowEvents.Foreground, change =>
        {
            if (change.Window == target.Handle) Interlocked.CompareExchange(ref focus, 1, 0);
            else Interlocked.CompareExchange(ref focus, 2, 1);
        }, ownProcess: true);
        void Paused()
        {
            if (SessionPause.Paused) Volatile.Write(ref cancelled, 1);
        }
        SessionPause.Changed += Paused;
        Paused();
        try
        {
            return await Task.Run(() => CaptureWindowAsync(target,
                () => Volatile.Read(ref cancelled) != 0,
                () => Volatile.Read(ref focus) == 2,
                () => Interlocked.CompareExchange(ref focus, 1, 0)));
        }
        finally { SessionPause.Changed -= Paused; }
    }

    private static async Task<ScrollResult> CaptureWindowAsync(ScreenCapture.WindowTarget target, Func<bool> cancelled, Func<bool> lost, Action inFront)
    {
        var window = target.Handle;
        var point = new ScreenPoint(target.X, target.Y);
        if (cancelled()) return new(null, ScrollStop.Cancelled);
        if (!Fits(target.Viewport.Width, target.Viewport.Height)) return new(null, ScrollStop.Limit);
        if (WheelPoint(point.X, point.Y) is not { } position) return new(null, ScrollStop.Unavailable);
        if (!SameWindow()) return new(null, ScrollStop.WindowLost);
        if (Refused(Elevated(target.Process), AppInstallation.IsElevated())) return new(null, ScrollStop.Elevated);
        if (NativeWindowTracker.IsExternalFullScreen(window)) return new(null, ScrollStop.Unavailable);

        if (GetForegroundWindow() != window) SetForegroundWindow(window);
        for (var i = 0; i < 5 && GetForegroundWindow() != window && !cancelled() && !lost(); i++)
            await Task.Delay(40).ConfigureAwait(false);
        if (cancelled()) return new(null, ScrollStop.Cancelled);
        if (GetForegroundWindow() != window || lost()) return new(null, ScrollStop.WindowLost);
        inFront();

        var dpi = Displays.GetDpiForWindow(window);
        var monitor = MonitorFromPoint(point, 0);

        var viewport = target.Viewport;
        var wheeled = WindowFromPoint(point);
        if (wheeled != window && GetAncestor(wheeled, 2 /* GA_ROOT */) == window)
            viewport = Pane(viewport, Displays.Bounds(wheeled), point.X, point.Y);

        // The click that picked the window may still be drawing its ring: wait for it, a second at most.
        var edge = (int)Math.Ceiling(4 * Displays.DpiAt(point.X, point.Y) / 96d);
        for (var i = 0; ; i++)
        {
            viewport = ClearOfEdges(viewport, target.Display, edge, Blocked);
            if (i == 12 || cancelled() || !Blocked(viewport)) break;
            await Task.Delay(80).ConfigureAwait(false);
        }

        var gutter = GetSystemMetricsForDpi(2 /* SM_CXVSCROLL */, Displays.DpiAt(point.X, point.Y));
        return await RunAsync(() => ScreenCapture.Grab(viewport), Step, Status, () => Task.Delay(80), edgeGutter: gutter, answers: Answers).ConfigureAwait(false);

        // BitBlt reads the desktop, so what stands above the window is in the picture.
        bool Blocked(Int32Rect area)
        {
            var above = new List<Above>();
            var next = GetWindow(window, 3 /* GW_HWNDPREV */);
            for (var i = 0; next != 0 && i < 512; i++, next = GetWindow(next, 3))
                if (IsWindowVisible(next) && !IsIconic(next) && !Cloaked(next))
                {
                    GetWindowThreadProcessId(next, out var process);
                    above.Add(new(Displays.VisibleBounds(next), (GetWindowLong(next, -20 /* GWL_EXSTYLE */) & 0x20 /* WS_EX_TRANSPARENT */) != 0,
                        process == Environment.ProcessId, GetWindowDisplayAffinity(next, out var affinity) && affinity == 0x11 /* WDA_EXCLUDEFROMCAPTURE */));
                }
            return next != 0 || Covered(area, above, Reaches);
        }

        bool Reaches(int x, int y) => GetAncestor(WindowFromPoint(new ScreenPoint(x, y)), 2) == window;

        // Sent, not posted: a reply means the window is reading its messages.
        bool Answers() => SendMessageTimeout(wheeled, 0 /* WM_NULL */, 0, 0, 0x0002 /* SMTO_ABORTIFHUNG */, 1000, out _) != 0;

        bool SameWindow() => GetWindowThreadProcessId(window, out var process) == target.Thread && process == target.Process
            && IsWindowVisible(window) && !IsIconic(window) && !Cloaked(window);

        ScrollStop? Status()
        {
            if (cancelled() || GetAsyncKeyState(0x1B) < 0) return ScrollStop.Cancelled;
            if (lost() || GetForegroundWindow() != window || !SameWindow() || Displays.VisibleBounds(window) != target.Bounds
                || Displays.GetDpiForWindow(window) != dpi || !Displays.TryGetAreas(monitor, out var display, out _) || display != target.Display)
                return ScrollStop.WindowLost;
            // Refuse an obstructed viewport before and after taking each frame.
            return Blocked(viewport) ? ScrollStop.Occluded : null;
        }

        ScrollStop? Step()
        {
            var hit = WindowFromPoint(point);
            if (Status() is { } stopped) return stopped;
            if (hit == 0 || GetAncestor(hit, 2 /* GA_ROOT */) != window) return ScrollStop.Occluded;
            // Direct wheel message to the chosen child or top-level window. Never move the pointer or inject global input.
            const int wheelDown = -120 << 16;
            wheeled = hit;
            if (PostMessage(hit, 0x020A /* WM_MOUSEWHEEL */, wheelDown, position)) return null;
            return Marshal.GetLastWin32Error() == 5 /* ERROR_ACCESS_DENIED */ ? ScrollStop.Elevated : ScrollStop.Unavailable;
        }
    }

    internal static nint? WheelPoint(int x, int y) =>
        x is >= short.MinValue and <= short.MaxValue && y is >= short.MinValue and <= short.MaxValue
            ? unchecked((int)((uint)(ushort)x | ((uint)(ushort)y << 16))) : null;

    private static bool Cloaked(nint window) =>
        DwmGetWindowAttribute(window, 14 /* DWMWA_CLOAKED */, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    private static bool Elevated(uint id)
    {
        var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, id);
        if (process == 0) return false;
        try
        {
            if (!OpenProcessToken(process, 0x0008 /* TOKEN_QUERY */, out var token)) return false;
            try { return GetTokenInformation(token, 20 /* TokenElevation */, out var elevated, sizeof(int), out _) && elevated != 0; }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }

    [StructLayout(LayoutKind.Sequential)] private readonly record struct ScreenPoint(int X, int Y);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(ScreenPoint point, uint flags);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(ScreenPoint point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static extern nint SendMessageTimeout(nint window, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(nint window, out uint affinity);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint id);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(nint token, int kind, out int value, int size, out int used);
}
