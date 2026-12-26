using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Dockhaven.DesktopWidgets;

/// <summary>
/// What makes a window part of the desktop (the widgets and the shelves): owned by the desktop window, so it sits just above
/// the wallpaper, under every app window, and stays on "Show desktop". It never takes the focus by a click.
/// </summary>
internal static class DeskGround
{
    /// <summary>
    /// Call once, when the window has its handle. <paramref name="mayActivate"/>: a text box inside was clicked.
    /// <paramref name="inFront"/>: the window stands in front of the apps for now.
    /// </summary>
    internal static void Stand(HwndSource source, Func<bool> mayActivate, Func<bool> inFront)
    {
        source.AddHook((nint _, int message, nint _, nint lParam, ref bool handled) =>
        {
            if (message == WmMouseActivate && !mayActivate())
            {
                handled = true;
                return MaNoActivate;
            }
            if (message == WmWindowPosChanging && !inFront())
            {
                // Stay at the bottom of the z-order: clicks or activation must not lift it over apps.
                var pos = Marshal.PtrToStructure<WindowPos>(lParam);
                if ((pos.Flags & SwpNoZOrder) == 0)
                {
                    pos.InsertAfter = HwndBottom;
                    Marshal.StructureToPtr(pos, lParam, false);
                }
            }
            return 0;
        });
        var style = GetWindowLongPtr(source.Handle, GwlExStyle).ToInt64();
        SetWindowLongPtr(source.Handle, GwlExStyle, new nint((style | WsExToolWindow | WsExNoActivate) & ~WsExAppWindow));
    }

    /// <summary>Owned by the desktop window. Nothing happens while Explorer is not up.</summary>
    internal static void Attach(nint window)
    {
        var progman = FindWindow("Progman", null);
        if (window != 0 && progman != 0) SetWindowLongPtr(window, GwlpHwndParent, progman);
    }

    private const int WmMouseActivate = 0x0021, WmWindowPosChanging = 0x0046, MaNoActivate = 3;
    private const int GwlExStyle = -20, GwlpHwndParent = -8;
    private const long WsExToolWindow = 0x00000080, WsExNoActivate = 0x08000000, WsExAppWindow = 0x00040000;
    private const uint SwpNoZOrder = 0x0004;
    private static readonly nint HwndBottom = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public nint Window;
        public nint InsertAfter;
        public int X, Y, Width, Height;
        public uint Flags;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string className, string? windowName);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
