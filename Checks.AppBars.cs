using System.IO;
using System.Windows;
using Dockhaven.Models;

namespace Dockhaven;

internal static partial class Checks
{
    private static bool Overlaps(Int32Rect a, Int32Rect b, int tolerance = 2) =>
        a.X + a.Width - tolerance > b.X && a.X + tolerance < b.X + b.Width && a.Y + a.Height - tolerance > b.Y && a.Y + tolerance < b.Y + b.Height;

    private static string Describe(Int32Rect r) => $"{r.X},{r.Y} {r.Width}x{r.Height}";

    /// <summary>
    /// A window of this program's own, maximized on the display of each dock, must stop at that dock's strip. Both docks are checked: the full
    /// dock (the default) on the main display, on each of the four edges, and the compact docks on their displays. A dock that is not hiding itself
    /// and reserves nothing FAILS: before, an unregistered appbar printed PASS. Only an own window is moved: no other program's window is touched.
    /// </summary>
    private static async Task CheckAppBars(App app, TextWriter log)
    {
        var advanced = app.Prefs.AdvancedDock;
        var saved = app.FeaturePreferences.Current;
        try
        {
            app.Change(() => app.Prefs.AdvancedDock = true);
            await Task.Delay(1500);
            await CheckFullDockAppBar(app, saved, log);
            app.Change(() => app.Prefs.AdvancedDock = false);
            await Task.Delay(1500);
            await CheckCompactDockAppBars(app, log);
        }
        finally
        {
            app.FeaturePreferences.Save(saved);
            app.Change(() => app.Prefs.AdvancedDock = advanced);
        }
    }

    private static async Task CheckFullDockAppBar(App app, DockSettings saved, TextWriter log)
    {
        var main = Displays.Read().FirstOrDefault(display => display.Primary);
        if (main.Handle == 0) throw new InvalidOperationException("No main display.");
        foreach (var edge in new[] { DockEdge.Bottom, DockEdge.Top, DockEdge.Left, DockEdge.Right })
        {
            if (app.FeaturePreferences.Save(saved with { Edge = edge, AutoHide = AutoHideMode.Disabled }) is { } error) throw new InvalidOperationException(error);
            await Task.Delay(1500);
            var dock = app.FeatureDock ?? throw new InvalidOperationException("The full dock did not start.");
            if (dock.ReservedStrip is not { } strip)
                throw new InvalidOperationException($"The full dock on the {edge} edge reserved nothing (it is not hiding itself): a maximized window would run under it. [{dock.StripReason()}]");
            var surface = dock.SurfaceBounds();
            if (surface.X < strip.X - 4 || surface.Y < strip.Y - 4 || surface.X + surface.Width > strip.X + strip.Width + 4 || surface.Y + surface.Height > strip.Y + strip.Height + 4)
                throw new InvalidOperationException($"The full dock's surface ({Describe(surface)}) is not inside its strip ({Describe(strip)}) on the {edge} edge.");
            var test = new Window { Title = "Dockhaven appbar check", ShowInTaskbar = false, ShowActivated = false, Topmost = false, Left = -20000, Top = 0, Width = 300, Height = 200 };
            test.Show();
            try
            {
                var handle = Displays.Handle(test);
                if (!Displays.TryGetAreas(main.Handle, out var bounds, out var work)) throw new InvalidOperationException("The main display could not be read.");
                if (work.Width >= bounds.Width && work.Height >= bounds.Height)
                    throw new InvalidOperationException($"The full dock on the {edge} edge reserved nothing: the work area is the whole display.");
                Displays.Move(handle, new Int32Rect(work.X + 40, work.Y + 40, 400, 300));
                test.WindowState = WindowState.Maximized;
                await Task.Delay(600);
                var maximized = Displays.VisibleBounds(handle);
                if (Overlaps(maximized, strip))
                    throw new InvalidOperationException($"A maximized window runs under the full dock on the {edge} edge: window {Describe(maximized)}, strip {Describe(strip)}.");
                log.WriteLine($"PASS Maximized window stops at the full dock on the {edge} edge (strip {Describe(strip)}).");
            }
            finally { test.Close(); }
        }
    }

    private static async Task CheckCompactDockAppBars(App app, TextWriter log)
    {
        var docks = app.Docks.Where(dock => dock.IsVisible).ToArray();
        if (docks.Length == 0)
        {
            log.WriteLine("SKIP compact dock appbar check: no compact dock is on screen.");
            return;
        }
        foreach (var dock in docks)
        {
            dock.Reposition();
            await Task.Delay(500);
            var edge = dock.CurrentEdge;
            var test = new Window { Title = "Dockhaven appbar check", ShowInTaskbar = false, ShowActivated = false, Topmost = false, Left = -20000, Top = 0, Width = 300, Height = 200 };
            test.Show();
            try
            {
                var handle = Displays.Handle(test);
                if (!Displays.TryGetAreas(dock.Display.Handle, out var bounds, out var work)) throw new InvalidOperationException($"Display {dock.Display.Id} could not be read.");
                Displays.Move(handle, new Int32Rect(work.X + 40, work.Y + 40, 400, 300));
                test.WindowState = WindowState.Maximized;
                await Task.Delay(600);
                var maximized = Displays.VisibleBounds(handle);
                var dockBounds = Displays.Bounds(Displays.Handle(dock));
                var reserves = dock.ReservesStrip;
                // A dock that hides itself reserves nothing, on purpose; any other dock must.
                if (!app.Prefs.AutoHide && !reserves)
                    throw new InvalidOperationException($"The {edge} dock on {dock.Display.Id} reserved nothing, although it is not hiding itself.");
                if (reserves && Overlaps(maximized, dockBounds, 0))
                    throw new InvalidOperationException($"A maximized window runs under the {edge} dock on {dock.Display.Id}: window {Describe(maximized)}, dock {Describe(dockBounds)}.");
                if (reserves && work.Width >= bounds.Width && work.Height >= bounds.Height)
                    throw new InvalidOperationException($"The {edge} dock on {dock.Display.Id} reserved nothing: the work area is the whole display.");
                log.WriteLine($"PASS Maximized window stops at the {edge} compact dock on {dock.Display.Id} (dock reserves: {reserves}).");
            }
            finally { test.Close(); }
        }
    }
}
