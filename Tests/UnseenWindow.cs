using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Dockhaven.Tests;

/// <summary>
/// A real window that nobody sees: it is cloaked before it is shown, so it can be minimized as any other. It never takes the
/// focus and has no taskbar button. It is not a tool window, so Windows gives its restore rectangle in workspace coordinates.
/// </summary>
internal sealed class UnseenWindow : IDisposable
{
    private readonly HwndSource _source = new(new HwndSourceParameters("unseen test")
    {
        WindowStyle = 0x00CF0000 /* overlapped */, ExtendedWindowStyle = 0x08000000 /* no activate */,
        PositionX = 120, PositionY = 130, Width = 640, Height = 480
    });

    internal UnseenWindow()
    {
        var cloak = 1;
        Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(Handle, 13 /* DWMWA_CLOAK */, ref cloak, sizeof(int)));
        ShowWindow(Handle, 4 /* SW_SHOWNOACTIVATE */);
    }

    internal nint Handle => _source.Handle;
    internal void Minimize() => ShowWindow(Handle, 7 /* SW_SHOWMINNOACTIVE */);
    internal void Restore() => ShowWindow(Handle, 4 /* SW_SHOWNOACTIVATE */);
    public void Dispose() => _source.Dispose();

    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
