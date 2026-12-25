using System.Runtime.InteropServices;
using System.Windows;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>
/// Does a window stand behind the dock? The answer for smart auto-hide and the dock's grey glass. The window stack is walked from
/// the top down to the first app window of the dock's display, so a click on another display changes nothing (issue 7). Runs when
/// a window does something, never on a timer, and reads no further than it has to. Screen pixels.
/// </summary>
internal static class DockOverlap
{
    /// <summary>What is asked of a window that is visible, not minimized and not cloaked.</summary>
    internal readonly record struct Facts(nint Window, string Class, bool Own, bool OnDockDisplay, int ExStyle, bool Owned, bool Maximized, Int32Rect Bounds);

    private const int Topmost = 0x8, ClickThrough = 0x20, Tool = 0x80, AppWindow = 0x40000, NeverActivates = 0x08000000;

    /// <summary>
    /// True when a window reaches behind the dock's place. A topmost, tool or owned window that does not reach it is passed over (small
    /// overlays and dialogs sit above the app); the first app window of the dock's display ends the search. <c>Window</c> is the one
    /// that gave the answer, 0 when the display shows none.
    /// </summary>
    internal static (bool Behind, nint Window) Find(IEnumerable<Facts> fromTop, Int32Rect dockPlace)
    {
        foreach (var window in fromTop)
        {
            // The desktop is the lowest window, and after Win+D it lies above what could not be minimized: nothing below it is seen.
            // It spans every display, so it is asked before the display.
            if (window.Class is "Progman" or "WorkerW" && ScreenGlass.Meet(window.Bounds, dockPlace)) return (false, 0);
            // Overlays that clicks go through, or that never become the window in front, lie over the whole screen on many PCs.
            if (window.Own || !window.OnDockDisplay || window.Bounds.Width <= 0 || window.Bounds.Height <= 0
                || (window.ExStyle & (ClickThrough | NeverActivates)) != 0
                || window.Class is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") continue;
            if (window.Maximized || ScreenGlass.Meet(window.Bounds, dockPlace)) return (true, window.Window);
            if ((window.ExStyle & Topmost) == 0 && ((window.ExStyle & AppWindow) != 0 || (window.ExStyle & Tool) == 0 && !window.Owned))
                return (false, window.Window);
        }
        return (false, 0);
    }

    /// <summary>The dock window without its inner part, which is headroom (room for grown icons), not dock: a window may reach into it.</summary>
    internal static Int32Rect DockPlace(Int32Rect window, DockEdge edge, double scale)
    {
        var room = (int)Math.Round(TaskbarReplacementSession.DockHeadroomDips * scale);
        var (x, y, width, height) = (window.X, window.Y, window.Width, window.Height);
        return edge switch
        {
            DockEdge.Top => new(x, y, width, Math.Max(0, height - room)),
            DockEdge.Left => new(x, y, Math.Max(0, width - room), height),
            DockEdge.Right => new(x + room, y, Math.Max(0, width - room), height),
            _ => new(x, y + room, width, Math.Max(0, height - room))
        };
    }

    /// <summary>
    /// A window moved, closed or was minimized: could that change the answer? Only the window that gave it and the one in front
    /// (dragged over from another display) matter.
    /// </summary>
    internal static bool Concerns(WindowEvent e, nint tested, nint foreground) =>
        e.Kind is WindowEvents.LocationChange or WindowEvents.Hide or WindowEvents.Destroy or WindowEvents.Cloaked
            or WindowEvents.MinimizeStart or WindowEvents.MinimizeEnd
        && (e.Window == tested || e.Window == foreground);

    internal static (bool Behind, nint Window) Look(nint dock)
    {
        var place = DockPlace(Displays.Bounds(dock), DockGeometry.Edge, Displays.GetDpiForWindow(dock) / 96d);
        return Find(Stack(dock), place);
    }

    /// <summary>The visible, not minimized and not cloaked windows of the desktop, from the top down.</summary>
    internal static IEnumerable<Facts> Stack(nint dock)
    {
        var display = Displays.MonitorFromWindow(dock, 2 /* nearest */);
        var window = GetTopWindow(0);
        // Windows can be restacked while they are walked: the count ends a walk that goes round.
        for (var i = 0; window != 0 && i < 4000; i++, window = GetWindow(window, 2 /* GW_HWNDNEXT */))
        {
            if (!IsWindowVisible(window) || IsIconic(window)
                || DwmGetWindowAttribute(window, 14 /* DWMWA_CLOAKED */, out var cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
            GetWindowThreadProcessId(window, out var process);
            var name = new char[32];
            var owner = GetWindow(window, 4 /* GW_OWNER */);
            yield return new(window, new string(name, 0, GetClassName(window, name, name.Length)), process == (uint)Environment.ProcessId,
                Displays.MonitorFromWindow(window, 0 /* none when off every display */) == display,
                GetWindowLong(window, -20 /* GWL_EXSTYLE */), owner != 0 && IsWindowVisible(owner), WindowPlacement.IsZoomed(window), Displays.Bounds(window));
        }
    }

    [DllImport("user32.dll")] private static extern nint GetTopWindow(nint parent);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint next);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, [Out] char[] name, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
}
