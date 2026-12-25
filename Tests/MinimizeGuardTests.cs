using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Every window here is the test's own and cloaked: nobody sees it, and only it is minimized.</summary>
[Collection("UiText")]
public class MinimizeGuardTests
{
    [Fact]
    public void AMinimizedSurfaceComesBackInPlaceWithoutTheFocus() => OnWindow((window, handle, putBack) =>
    {
        var before = Rect(handle);
        var foreground = GetForegroundWindow();

        ShowWindow(handle, ShowMinNoActive);
        Pump();

        Assert.False(IsIconic(handle));
        Assert.True(IsWindowVisible(handle));
        Assert.Equal(WindowState.Normal, window.WindowState);
        Assert.Equal(before, Rect(handle));
        Assert.Equal(1, putBack());
        Assert.NotEqual(handle, GetForegroundWindow());
        if (foreground != 0) Assert.Equal(foreground, GetForegroundWindow());
    });

    [Fact]
    public void TheMinimizeCommandIsIgnored() => OnWindow((window, handle, putBack) =>
    {
        SendMessage(handle, 0x0112 /* WM_SYSCOMMAND */, 0xF020 /* SC_MINIMIZE */, 0);

        Assert.False(IsIconic(handle)); // before any message is handled: it never minimized
        Pump();
        Assert.Equal(0, putBack());
    });

    [Fact]
    public void AHiddenSurfaceStaysHiddenAndReturnsNormalWhenShown() => OnWindow((window, handle, putBack) =>
    {
        var before = Rect(handle);
        ShowWindow(handle, 0 /* SW_HIDE, as the dock does for a full-screen app */);

        ShowWindow(handle, ShowMinNoActive);
        Pump();
        Assert.False(IsWindowVisible(handle));

        ShowWindow(handle, 4 /* SW_SHOWNOACTIVATE */);
        Pump();
        Assert.True(IsWindowVisible(handle));
        Assert.False(IsIconic(handle));
        Assert.Equal(before, Rect(handle));
    });

    [Fact]
    public void ASurfaceHiddenByWpfAndMinimizedIsNormalWhenShownAgain() => OnWindow((window, handle, putBack) =>
    {
        var before = Rect(handle);
        window.Hide();
        ShowWindow(handle, ShowMinNoActive);
        Pump();
        Assert.False(IsWindowVisible(handle));

        window.Show();
        Pump();
        Assert.False(IsIconic(handle));
        Assert.Equal(before, Rect(handle));
    });

    private const int ShowMinNoActive = 7;

    private static void OnWindow(Action<Window, nint, Func<int>> body) => Sta.Run(() =>
    {
        var putBack = 0;
        var window = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 120, Top = 130, Width = 320, Height = 80
        };
        try
        {
            MinimizeGuard.Watch(window, () => putBack++);
            var handle = new WindowInteropHelper(window).EnsureHandle();
            var cloak = 1;
            Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(handle, 13 /* DWMWA_CLOAK */, ref cloak, sizeof(int)));
            window.Show();
            Pump();
            body(window, handle, () => putBack);
        }
        finally
        {
            window.Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static (int, int, int, int) Rect(nint window)
    {
        GetWindowRect(window, out var r);
        return (r.Left, r.Top, r.Right, r.Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out NativeRect rect);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
