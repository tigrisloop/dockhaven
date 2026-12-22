using System.Diagnostics;
using System.IO;

namespace Dockhaven;

internal static partial class Checks
{
    /// <summary>
    /// DOCKHAVEN_CHECK_ONLY=memory: opens and closes each big window ten times and prints the program's private memory after the first, the
    /// fifth and the tenth time. What a window loads once and keeps shows between "before" and "1"; a leak shows as growth from 5 to 10.
    /// </summary>
    private static async Task CheckMemory(App app, TextWriter log)
    {
        app.Change(() => app.Prefs.AdvancedDock = true);
        await Task.Delay(6000);
        var dock = app.FeatureDock ?? throw new InvalidOperationException("The full dock did not start.");
        var leaks = new List<string>();
        await Measure("Settings", () => dock.OpenFeatureSettings(), () => app.Windows.OfType<SettingsWindow>().Single().Close());
        await Measure("Start", () => StartMenuWindow.Toggle(dock.DockSurface, (Edge)app.FeaturePreferences.Current.Edge, app.FeaturePreferences.Current, []),
            () => app.Windows.OfType<StartMenuWindow>().Single().Close());
        await Measure("App grid", AppGridWindow.Toggle, () => app.Windows.OfType<AppGridWindow>().Single().Close());
        await Measure("Control Center", () => ControlCenter.Shared.Toggle(), () => ControlCenter.Shared.Close(animated: false));
        await Measure("Notification Center", () => NotificationCenter.Shared.Toggle(), () => NotificationCenter.Shared.Close(animated: false));
        await Measure("Standby", StandbyWindow.Open, () => { if (StandbyWindow.IsOpen) StandbyWindow.Toggle(); });
        if (leaks.Count > 0) throw new InvalidOperationException("Memory grows every time a window opens: " + string.Join("; ", leaks));
        log.WriteLine("PASS no window keeps more memory each time it opens.");

        async Task Measure(string name, Action open, Action close)
        {
            var (before, fifth) = (Private(), 0L);
            var line = $"Memory, {name}: before {before} MB";
            for (var i = 1; i <= 10; i++)
            {
                open();
                await Task.Delay(700);
                close();
                await Task.Delay(250);
                if (i is not (1 or 5 or 10)) continue;
                await Task.Delay(400);
                var now = Private();
                line += $", {i}: {now}";
                if (i == 5) fifth = now;
                if (i == 10 && now - fifth > 15) leaks.Add($"{name} {fifth} to {now} MB in 5 openings");
            }
            log.WriteLine(line + ".");
        }

        static long Private()
        {
            for (var i = 0; i < 2; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
            using var process = Process.GetCurrentProcess();
            return process.PrivateMemorySize64 >> 20;
        }
    }
}
