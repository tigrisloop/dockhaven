using System.Runtime.InteropServices;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class UsbWatcherWindowTests
{
    private delegate bool EnumProc(nint window, nint lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, nint lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);

    private static bool IsTopLevel(nint handle)
    {
        var found = false;
        // EnumWindows lists top-level windows only; message-only windows (HWND_MESSAGE) are left out, and so are they from device broadcasts.
        EnumWindows((window, _) => { if (window == handle) found = true; return !found; }, 0);
        return found;
    }

    [Fact]
    public void TheDeviceChangeWindowIsATopLevelHiddenWindowSoItGetsTheBroadcast() => Sta.Run(() =>
    {
        using var source = UsbDeviceWatcher.CreateWindow();
        Assert.NotEqual(0, source.Handle);
        Assert.True(IsTopLevel(source.Handle), "WM_DEVICECHANGE is broadcast to top-level windows only");
        Assert.False(IsWindowVisible(source.Handle));
    });

    [Fact]
    public void AMessageOnlyWindowIsNotTopLevel() => Sta.Run(() =>
    {
        // The proof that the test above means something: the old window (HWND_MESSAGE parent) is not in the list.
        using var source = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("DockhavenUsbTest") { ParentWindow = new nint(-3), Width = 0, Height = 0 });
        Assert.False(IsTopLevel(source.Handle));
    });
}
