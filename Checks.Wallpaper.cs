using System.IO;
using System.Runtime.InteropServices;
using Dockhaven.Services;

namespace Dockhaven;

internal static partial class Checks
{
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, nint extra);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nint extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowW(string cls, string? title);

    /// <summary>
    /// With a live wallpaper running, a right-click on the desktop must still open the desktop's own menu.
    /// Needs a short test video (set DOCKHAVEN_TEST_VIDEO to its path; skipped without it). It shows the desktop for a moment
    /// (Win+D), first as a control without a wallpaper, then with one, and puts every window back afterwards.
    /// </summary>
    private static async Task CheckWallpaperClicksPassThrough(TextWriter log)
    {
        var video = Environment.GetEnvironmentVariable("DOCKHAVEN_TEST_VIDEO");
        if (string.IsNullOrEmpty(video) || !File.Exists(video)) { log.WriteLine("SKIP wallpaper click-through (set DOCKHAVEN_TEST_VIDEO)."); return; }
        var width = (int)System.Windows.SystemParameters.PrimaryScreenWidth;
        var height = (int)System.Windows.SystemParameters.PrimaryScreenHeight;
        LiveWallpaper.Apply(false, null);

        if (!await MenuOnDesktop(width, height))
        {
            log.WriteLine("SKIP wallpaper click-through (this PC cannot open the desktop menu by a scripted right-click even without a wallpaper).");
            return;
        }
        try
        {
            LiveWallpaper.Apply(true, video);
            for (var i = 0; i < 80 && !LiveWallpaper.BrowserStarted; i++) await Task.Delay(250);
            if (!LiveWallpaper.BrowserStarted) throw new InvalidOperationException("The wallpaper browser never started.");
            await Task.Delay(1000);
            if (!LiveWallpaper.ClickThroughConfigured) throw new InvalidOperationException("The wallpaper's layered click-through styles were lost after WebView2 started.");
            if (!await MenuOnDesktop(width, height))
                throw new InvalidOperationException("A right-click on the desktop did not open the desktop menu while the live wallpaper was running.");
            log.WriteLine("PASS A right-click on the desktop opened the desktop menu while a live wallpaper was running.");
        }
        finally { LiveWallpaper.Apply(false, null); }
    }

    /// <summary>Shows the desktop, right-clicks an empty spot and reports whether a context menu (#32768) appeared; then restores the windows.</summary>
    private static async Task<bool> MenuOnDesktop(int width, int height)
    {
        dynamic? shell = Type.GetTypeFromProgID("Shell.Application") is { } type ? Activator.CreateInstance(type) : null;
        try
        {
            shell?.MinimizeAll();
            await Task.Delay(2000);
            SetCursorPos(width * 3 / 10, height * 4 / 10);
            await Task.Delay(300);
            mouse_event(0x0008, 0, 0, 0, 0); mouse_event(0x0010, 0, 0, 0, 0); // right button down, up
            var open = false;
            for (var i = 0; i < 15 && !open; i++) { await Task.Delay(100); open = FindWindowW("#32768", null) != 0; }
            if (open) { keybd_event(0x1B, 0, 0, 0); keybd_event(0x1B, 0, 2, 0); await Task.Delay(300); } // Escape closes the menu
            return open;
        }
        finally
        {
            shell?.UndoMinimizeALL();
            await Task.Delay(800);
        }
    }
}
