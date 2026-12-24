using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;

namespace Dockhaven.Services;

/// <summary>What <see cref="WindowMover"/> asks of Windows.</summary>
internal sealed class NativeWindows : IWindowSystem
{
    public WindowId? Identify(nint window)
    {
        if (!IsWindow(window) || GetWindowThreadProcessId(window, out var process) == 0) return null;
        var handle = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, process);
        if (handle == 0) return null;
        try { return GetProcessTimes(handle, out var started, out _, out _, out _) ? new(window, started) : null; }
        finally { CloseHandle(handle); }
    }

    public WindowTraits Traits(nint window)
    {
        var traits = WindowTraits.None;
        var thread = GetWindowThreadProcessId(window, out var process);
        if (process == (uint)Environment.ProcessId) traits |= WindowTraits.Own;
        if (!IsWindowVisible(window)) traits |= WindowTraits.Hidden;
        if (DwmGetWindowAttribute(window, 14 /* DWMWA_CLOAKED */, out var cloaked, sizeof(int)) == 0 && cloaked != 0) traits |= WindowTraits.Cloaked;
        var minimized = IsIconic(window);
        var maximized = WindowPlacement.IsZoomed(window);
        if (minimized) traits |= WindowTraits.Minimized;
        if (maximized) traits |= WindowTraits.Maximized;
        // A maximized window with its title bar is not full screen, even where it covers the whole display (see FullScreen).
        if (!(maximized && (GetWindowLong(window, -16 /* GWL_STYLE */) & 0x00C00000 /* WS_CAPTION */) == 0x00C00000)
            && NativeWindowTracker.CoversAScreen(window)) traits |= WindowTraits.FullScreen;
        if (NativeWindowTracker.IsElevated(window)) traits |= WindowTraits.Elevated;
        if (IsHungAppWindow(window)) traits |= WindowTraits.Hung;
        // Minimized windows sit far off the screen too; Show desktop moves the others there.
        if (!minimized && Displays.Bounds(window) is { IsEmpty: false, X: <= -30000 }) traits |= WindowTraits.Parked;
        var gui = new GuiThread { Size = Marshal.SizeOf<GuiThread>() };
        if (GetGUIThreadInfo(thread, ref gui) && (gui.Flags & 0x2 /* GUI_INMOVESIZE */) != 0 && gui.MoveSize == window) traits |= WindowTraits.Dragged;
        return traits;
    }

    public (Int32Rect Bounds, Int32Rect Frame)? Rects(nint window) =>
        Displays.Bounds(window) is { IsEmpty: false } bounds ? (bounds, Displays.VisibleBounds(window)) : null;

    public WindowPlace? Place(nint window)
    {
        var placement = new Placement { Length = Marshal.SizeOf<Placement>() };
        var bounds = Displays.Bounds(window);
        if (bounds.Width <= 0 || bounds.Height <= 0 || !GetWindowPlacement(window, ref placement)) return null;
        var normal = placement.Normal;
        return new(WindowPlacement.IsZoomed(window), bounds, new(normal.Left, normal.Top, normal.Right - normal.Left, normal.Bottom - normal.Top));
    }

    public void Unmaximize(nint window) => ShowWindow(window, 4 /* SW_SHOWNOACTIVATE */);

    public bool SetBounds(nint window, Int32Rect bounds)
    {
        try { Displays.Move(window, bounds); return true; }
        catch (Win32Exception ex) { AppLog.Write("Window move: " + ex.Message); return false; }
    }

    public bool PutBack(nint window, WindowPlace place)
    {
        var minimized = IsIconic(window);
        if (place.Maximized || minimized || WindowPlacement.IsZoomed(window))
        {
            var normal = place.Normal;
            var placement = new Placement
            {
                Length = Marshal.SizeOf<Placement>(),
                Normal = new() { Left = normal.X, Top = normal.Y, Right = normal.X + normal.Width, Bottom = normal.Y + normal.Height },
                // A minimized window stays minimized and comes back maximized or at its old restore rectangle.
                Flags = minimized && place.Maximized ? 0x2 /* WPF_RESTORETOMAXIMIZED */ : 0,
                Show = minimized ? 7 /* SW_SHOWMINNOACTIVE */ : place.Maximized ? 3 /* SW_SHOWMAXIMIZED */ : 4 /* SW_SHOWNOACTIVATE */
            };
            if (!SetWindowPlacement(window, ref placement)) return false;
            if (minimized || place.Maximized) return true;
        }
        // Twice at most: a window that crosses to a display with another scale resizes itself on the way.
        return SetBounds(window, place.Bounds) && (Displays.Bounds(window) == place.Bounds || SetBounds(window, place.Bounds));
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rectangle { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Placement { public int Length, Flags, Show, MinX, MinY, MaxX, MaxY; public Rectangle Normal; }
    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThread { public int Size, Flags; public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret; public Rectangle CaretRect; }

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsHungAppWindow(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowPlacement(nint window, ref Placement placement);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPlacement(nint window, ref Placement placement);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThread info);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint process);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetProcessTimes(nint process, out long created, out long exited, out long kernel, out long user);
}
