using System.IO;
using System.Windows;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

internal static partial class Checks
{
    private static async Task CheckHotCorners(App app, TextWriter log)
    {
        var display = Displays.Read().First(d => d.Primary);
        if (!Displays.TryGetAreas(display.Handle, out var bounds, out _) || !GetCursorPos(out var cursor))
            throw new InvalidOperationException("The hot corner check could not read the interactive desktop.");
        var saved = app.FeaturePreferences.Current;
        var corner = new HotCornerSettings(Enabled: true, DelayMs: 200, TopLeft: "quicksearch");
        try
        {
            app.Change(() => app.Prefs.AdvancedDock = true);
            Save(corner with { OffDisplays = [display.Key] });
            if (!SetCursorPos(bounds.X + 2, bounds.Y + 2))
                throw new InvalidOperationException("The hot corner check could not move the pointer.");
            await Task.Delay(650);
            if (app.Windows.OfType<QuickSearchWindow>().Any())
                throw new InvalidOperationException("A hot corner fired on an excluded display.");
            Save(corner);
            for (var i = 0; i < 20 && !app.Windows.OfType<QuickSearchWindow>().Any(); i++)
                await Task.Delay(100);
            if (!app.Windows.OfType<QuickSearchWindow>().Any())
            {
                GetCursorPos(out var actual);
                var foreground = NativeWindowTracker.GetForegroundApplicationWindow();
                var foregroundApp = NativeWindowTracker.ExecutablePathOf(foreground);
                throw new InvalidOperationException($"Hot corner did not open Quick Search. Expected pointer ({bounds.X + 2}, {bounds.Y + 2}), read ({actual.X}, {actual.Y}), paused={SessionPause.Paused}, full-screen foreground={NativeWindowTracker.IsExternalFullScreen(foreground)} ({Path.GetFileName(foregroundApp)}).");
            }
            log.WriteLine("PASS Hot Corners respected the display exclusion and opened Quick Search after the pointer dwell.");
        }
        finally
        {
            SetCursorPos(cursor.X, cursor.Y);
            foreach (var search in app.Windows.OfType<QuickSearchWindow>().ToArray()) search.Close();
            app.FeaturePreferences.Save(saved);
        }

        void Save(HotCornerSettings settings)
        {
            if (app.FeaturePreferences.Save(saved with { HotCorners = settings }) is { } error)
                throw new InvalidOperationException(error);
        }
    }
}
