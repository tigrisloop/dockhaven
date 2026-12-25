using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Dockhaven.Services;

/// <summary>
/// A Dockhaven surface (a dock, the top bar, the island, a widget, a panel) does not stay minimized: Win+M, "minimize all" or a
/// screenshot tool that minimizes every window brings it back at once, without the focus. Settings and dialogs are not watched.
/// Only the window's own messages are used, so it costs nothing until something happens to the window.
/// </summary>
internal static class MinimizeGuard
{
    private static readonly DependencyProperty Watched =
        DependencyProperty.RegisterAttached("MinimizeGuarded", typeof(bool), typeof(MinimizeGuard));

    /// <summary>Whether this window is guarded: the self-check minimizes every such window.</summary>
    internal static bool IsWatching(Window window) => (bool)window.GetValue(Watched);

    /// <summary>Guards the window from now on. <paramref name="putBack"/> runs after it came back, to stand it in its place again.</summary>
    internal static void Watch(Window window, Action? putBack = null)
    {
        window.SetValue(Watched, true);
        if (new WindowInteropHelper(window).Handle != 0) Hook();
        else window.SourceInitialized += (_, _) => Hook();

        void Hook()
        {
            var handle = new WindowInteropHelper(window).Handle;
            var wasHidden = false;

            void Restore()
            {
                // Hidden (a full-screen app, the island's Hide) stays hidden; it is looked at again when it is shown.
                if (!IsIconic(handle) || !IsWindowVisible(handle)) return;
                ShowWindow(handle, ShowNoActivate);
                putBack?.Invoke();
            }

            HwndSource.FromHwnd(handle)!.AddHook((nint _, int message, nint wParam, nint _, ref bool handled) =>
            {
                if (message == WmSysCommand && (wParam & 0xFFF0) == ScMinimize) handled = true;
                else if (message == WmWindowPosChanged && !IsIconic(handle)) wasHidden = !IsWindowVisible(handle);
                else if (message == WmSize && wParam == SizeMinimized)
                {
                    var hide = wasHidden;
                    window.Dispatcher.BeginInvoke(() =>
                    {
                        // Minimizing a hidden window shows it, as a stub: hidden again, so it does not appear over what hid it.
                        if (hide) ShowWindow(handle, Hide);
                        else Restore();
                    });
                }
                return 0;
            });
            window.IsVisibleChanged += (_, _) => { if (window.IsVisible) window.Dispatcher.BeginInvoke(Restore); };
        }
    }

    private const int WmSize = 0x0005, WmWindowPosChanged = 0x0047, WmSysCommand = 0x0112;
    private const nint SizeMinimized = 1, ScMinimize = 0xF020;
    private const int Hide = 0, ShowNoActivate = 4;

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint window);
}
