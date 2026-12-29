using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;

namespace Dockhaven.Services;

/// <summary>
/// What <see cref="WindowMover"/> asks of Windows. No call here waits for another program: it may have stopped answering.
/// What changes a window is posted to it (and done there when it answers again); reading is Windows' own.
/// </summary>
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

    public WindowTraits Traits(nint window) => Traits(window, 200);

    public WindowTraits Traits(nint window, int ping)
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
        if (IsFullScreen(GetWindowLong(window, -16 /* GWL_STYLE */), () => NativeWindowTracker.CoversAScreen(window)))
            traits |= WindowTraits.FullScreen;
        if (NativeWindowTracker.IsElevated(window)) traits |= WindowTraits.Elevated;
        // Windows calls a program hung after five seconds only, so it is asked as well.
        if (IsHungAppWindow(window) || ping > 0 && !Answers(window, ping)) traits |= WindowTraits.Hung;
        // Minimized windows sit far off the screen too; Show desktop moves the others there.
        if (!minimized && Displays.Bounds(window) is { IsEmpty: false, X: <= -30000 }) traits |= WindowTraits.Parked;
        var gui = new GuiThread { Size = Marshal.SizeOf<GuiThread>() };
        if (GetGUIThreadInfo(thread, ref gui) && (gui.Flags & 0x2 /* GUI_INMOVESIZE */) != 0 && gui.MoveSize == window) traits |= WindowTraits.Dragged;
        return traits;
    }

    internal static nint DraggedWindow()
    {
        var gui = new GuiThread { Size = Marshal.SizeOf<GuiThread>() };
        return GetGUIThreadInfo(0, ref gui) && (gui.Flags & 0x2 /* GUI_INMOVESIZE */) != 0 ? gui.MoveSize : 0;
    }

    public bool CanTile(nint window) => Tiling.TilingDesktop.CanTile(window);
    public bool DraggingAnyWindow => DraggedWindow() != 0;

    internal static bool Minimized(nint window) => IsIconic(window);
    public Display[] Screens() => Displays.Read();
    public nint Foreground() => GetForegroundWindow();

    public void Activate(nint window)
    {
        if (IsWindow(window) && Answers(window)) SetForegroundWindow(window);
    }

    /// <summary>A window with its title bar is not full screen, however large it is: a tiled or maximized one can cover a display.</summary>
    internal static bool IsFullScreen(int style, Func<bool> coversAScreen) =>
        (style & 0x00C00000 /* WS_CAPTION */) != 0x00C00000 && coversAScreen();

    /// <summary>
    /// Windows gives and takes a window's restore rectangle in workspace coordinates, which count from the top left of the work
    /// area of its display, so a bar on the top or left edge shifts them. A <see cref="WindowPlace"/> holds screen pixels, which
    /// stay true when such a bar comes or goes. Recovery/Recovery.cs does the same.
    /// </summary>
    internal static Int32Rect BetweenScreenAndWorkspace(Int32Rect rect, Int32Rect display, Int32Rect work, bool toScreen)
    {
        var sign = toScreen ? 1 : -1;
        return new(rect.X + sign * (work.X - display.X), rect.Y + sign * (work.Y - display.Y), rect.Width, rect.Height);
    }

    /// <summary>A tool window's restore rectangle is in screen pixels already.</summary>
    private static Int32Rect Converted(nint window, Int32Rect rect, bool toScreen)
    {
        if ((GetWindowLong(window, -20 /* GWL_EXSTYLE */) & 0x80 /* WS_EX_TOOLWINDOW */) != 0) return rect;
        var area = new Rectangle { Left = rect.X, Top = rect.Y, Right = rect.X + rect.Width, Bottom = rect.Y + rect.Height };
        return Displays.TryGetAreas(MonitorFromRect(ref area, 2 /* nearest */), out var display, out var work)
            ? BetweenScreenAndWorkspace(rect, display, work, toScreen) : rect;
    }

    public bool Arranged(nint window) => IsWindowArranged(window);

    public bool Sizable(nint window) => (GetWindowLong(window, -16 /* GWL_STYLE */) & 0x00040000 /* WS_THICKFRAME */) != 0;

    public (Int32Rect Bounds, Int32Rect Frame)? Rects(nint window) =>
        Displays.Bounds(window) is { IsEmpty: false } bounds ? (bounds, Displays.VisibleBounds(window)) : null;

    public WindowPlace? Place(nint window)
    {
        var placement = new Placement { Length = Marshal.SizeOf<Placement>() };
        var bounds = Displays.Bounds(window);
        if (bounds.Width <= 0 || bounds.Height <= 0 || !GetWindowPlacement(window, ref placement)) return null;
        var normal = placement.Normal;
        var maximized = WindowPlacement.IsZoomed(window) || IsIconic(window) && (placement.Flags & 0x2 /* WPF_RESTORETOMAXIMIZED */) != 0;
        return new(maximized, bounds,
            Converted(window, new(normal.Left, normal.Top, normal.Right - normal.Left, normal.Bottom - normal.Top), toScreen: true));
    }

    public void Unmaximize(nint window)
    {
        ShowWindowAsync(window, 4 /* SW_SHOWNOACTIVATE */);
        if (Wait(() => !WindowPlacement.IsZoomed(window))) Answers(window);
    }

    /// <summary>True when the program has taken the move and is done with it. False when Windows refuses it or the program does not take it now.</summary>
    public bool SetBounds(nint window, Int32Rect bounds)
    {
        var before = Displays.Bounds(window);
        if (!Post(window, bounds)) return false;
        // Any change counts: a program may change the place asked for (a smallest size, whole text cells).
        var seen = Wait(() => Displays.Bounds(window) is var now && (now == bounds || now != before));
        // The answer comes when the program is done with the move, a size of its own choosing included.
        return Answers(window) && seen;
    }

    public bool Post(nint window, Int32Rect bounds)
    {
        try { Displays.Move(window, bounds, 0x4000 /* SWP_ASYNCWINDOWPOS */); return true; }
        catch (Win32Exception ex) { AppLog.Write("Window move: " + ex.Message); return false; }
    }

    /// <summary>A posted call is done when the window shows it. A busy program is not waited for.</summary>
    private static bool Wait(Func<bool> done)
    {
        var since = Environment.TickCount64;
        while (!done())
        {
            if (Environment.TickCount64 - since >= 200) return false;
            Thread.Sleep(5);
        }
        return true;
    }

    private static bool Answers(nint window, int milliseconds = 200) =>
        SendMessageTimeout(window, 0 /* WM_NULL */, 0, 0, 0x2 /* SMTO_ABORTIFHUNG */, (uint)milliseconds, out _) != 0;

    public bool PutBack(nint window, WindowPlace place)
    {
        var minimized = IsIconic(window);
        if (place.Maximized || minimized || WindowPlacement.IsZoomed(window))
        {
            var normal = Converted(window, place.Normal, toScreen: false);
            var placement = new Placement
            {
                Length = Marshal.SizeOf<Placement>(),
                Normal = new() { Left = normal.X, Top = normal.Y, Right = normal.X + normal.Width, Bottom = normal.Y + normal.Height },
                // A minimized window stays minimized and comes back maximized or at its old restore rectangle.
                Flags = (minimized && place.Maximized ? 0x2 /* WPF_RESTORETOMAXIMIZED */ : 0) | 0x4 /* WPF_ASYNCWINDOWPLACEMENT */,
                Show = minimized ? 7 /* SW_SHOWMINNOACTIVE */ : place.Maximized ? 3 /* SW_SHOWMAXIMIZED */ : 4 /* SW_SHOWNOACTIVATE */
            };
            if (!SetWindowPlacement(window, ref placement)) return false;
            // Maximizing activates the window: it has happened before the mover gives the focus back.
            if (!minimized && place.Maximized && Wait(() => WindowPlacement.IsZoomed(window))) Answers(window);
            if (minimized || place.Maximized) return true;
        }
        // Twice at most: a window that crosses to a display with another scale resizes itself on the way.
        return Post(window, place.Bounds) && (Displays.Bounds(window) == place.Bounds || Post(window, place.Bounds));
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rectangle { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Placement { public int Length, Flags, Show, MinX, MinY, MaxX, MaxY; public Rectangle Normal; }
    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThread { public int Size, Flags; public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret; public Rectangle CaretRect; }

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowArranged(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsHungAppWindow(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static extern nint SendMessageTimeout(nint window, uint message, nint w, nint l, uint flags, uint milliseconds, out nint result);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowPlacement(nint window, ref Placement placement);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPlacement(nint window, ref Placement placement);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThread info);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern nint MonitorFromRect(ref Rectangle rectangle, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint process);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetProcessTimes(nint process, out long created, out long exited, out long kernel, out long user);
}
