using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Dockhaven.Services;

namespace Dockhaven;

internal static partial class Checks
{
    /// <summary>
    /// Each guarded surface on screen is minimized, one by one, and has to come back to the same place without the focus, in the full
    /// dock and in the compact docks. Only Dockhaven's own windows are touched: Win+M and "minimize all" are never sent.
    /// </summary>
    private static async Task CheckMinimizeAll(App app, TextWriter log)
    {
        var advanced = app.Prefs.AdvancedDock;
        // A check run has no screen corners of its own.
        using var corners = new CornerWindows(app.Dispatcher);
        corners.Apply(new() { Enabled = true });
        try
        {
            foreach (var full in new[] { true, false })
            {
                app.Change(() => app.Prefs.AdvancedDock = full);
                await Task.Delay(1500);
                var surfaces = app.Windows.OfType<Window>().Where(w => w.IsVisible && MinimizeGuard.IsWatching(w)).ToArray();
                var dock = full ? typeof(MainWindow) : typeof(DockWindow);
                if (!surfaces.Any(w => w.GetType() == dock)) throw new InvalidOperationException($"The {dock.Name} is not on screen as a guarded surface.");
                // The corners are native windows, not WPF ones: looked up by their class and minimized like the rest.
                if (!FullScreen.AppInFront())
                {
                    var corner = FindCorner(0, 0, CornerWindows.ClassName, null);
                    if (corner == 0 || !MinimizeNative.IsWindowVisible(corner))
                        throw new InvalidOperationException("The screen corners are not on screen.");
                    MinimizeNative.ShowWindow(corner, 7 /* SW_SHOWMINNOACTIVE */);
                    await Task.Delay(600);
                    if (MinimizeNative.IsIconic(corner)) throw new InvalidOperationException("A screen corner stayed minimized.");
                }
                var checkedNames = new List<string>();
                foreach (var surface in surfaces)
                {
                    var handle = new WindowInteropHelper(surface).Handle;
                    if (!MinimizeNative.IsWindowVisible(handle)) continue; // hidden for a full-screen app: the guard's test covers it
                    var name = surface.GetType() == typeof(Window) ? surface.Title : surface.GetType().Name;
                    var tries = 0;
                again:
                    var before = Displays.Bounds(handle);
                    MinimizeNative.ShowWindow(handle, 7 /* SW_SHOWMINNOACTIVE */);
                    await Task.Delay(600);
                    if (MinimizeNative.IsIconic(handle)) throw new InvalidOperationException($"{name} stayed minimized.");
                    if (MinimizeNative.GetForegroundWindow() == handle) throw new InvalidOperationException($"{name} took the focus when it came back.");
                    var after = Displays.Bounds(handle);
                    // An app started or ended meanwhile: the dock is wider or narrower, so its edge is elsewhere. Ask again.
                    if ((after.Width != before.Width || after.Height != before.Height) && ++tries < 4)
                    {
                        log.WriteLine($"{name} changed its size from {before} to {after} while it was checked: once more.");
                        await Task.Delay(1500);
                        goto again;
                    }
                    if (after.X != before.X || after.Y != before.Y)
                        throw new InvalidOperationException($"{name} came back at {after} instead of {before}.");
                    checkedNames.Add(name);
                }
                log.WriteLine($"PASS minimized surfaces came back in place without the focus: {string.Join(", ", checkedNames)}.");
            }
        }
        finally
        {
            app.Change(() => app.Prefs.AdvancedDock = advanced);
        }
    }

    private static class MinimizeNative
    {
        [DllImport("user32.dll")] internal static extern bool ShowWindow(nint window, int command);
        [DllImport("user32.dll")] internal static extern bool IsIconic(nint window);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint window);
        [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "FindWindowExW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern nint FindCorner(nint parent, nint after, string className, string? title);
}
