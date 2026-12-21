using System.IO;
using System.Windows;

namespace Dockhaven;

internal static partial class Checks
{
    /// <summary>
    /// A window of this program's own, maximized on each display that has a dock, must stop at that dock's strip. A dock that is visible and
    /// does not auto-hide must have reserved it: when registration with Windows failed, the check fails (it does not trust the dock's own claim).
    /// Only an own window is moved: no other program's window is touched.
    /// </summary>
    private static async Task CheckAppBars(App app, TextWriter log)
    {
        var docks = app.Docks.Where(dock => dock.IsVisible).ToArray();
        if (docks.Length == 0)
        {
            log.WriteLine("SKIP appbar check: no compact dock is on screen (the full dock replaces them).");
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
                var read = Displays.TryGetAreas(dock.Display.Handle, out var bounds, out var work);
                if (!read) throw new InvalidOperationException($"Display {dock.Display.Id} could not be read.");
                Displays.Move(handle, new Int32Rect(work.X + 40, work.Y + 40, 400, 300));
                test.WindowState = WindowState.Maximized;
                await Task.Delay(600);
                var maximized = Displays.VisibleBounds(handle);
                var dockBounds = Displays.Bounds(Displays.Handle(dock));
                bool overlaps = maximized.X < dockBounds.X + dockBounds.Width && maximized.X + maximized.Width > dockBounds.X
                    && maximized.Y < dockBounds.Y + dockBounds.Height && maximized.Y + maximized.Height > dockBounds.Y;
                var reserves = dock.ReservesStrip;
                var expected = dock.ShouldReserveStrip;
                if (expected && !reserves)
                    throw new InvalidOperationException($"The {edge} dock on {dock.Display.Id} should reserve a strip (visible, no auto-hide) but is not registered with Windows.");
                if (expected && overlaps)
                    throw new InvalidOperationException($"A maximized window runs under the {edge} dock on {dock.Display.Id}: window {maximized.X},{maximized.Y} {maximized.Width}x{maximized.Height}, dock {dockBounds.X},{dockBounds.Y} {dockBounds.Width}x{dockBounds.Height}.");
                var shrunk = work.Width < bounds.Width || work.Height < bounds.Height;
                if (expected && !shrunk)
                    throw new InvalidOperationException($"The {edge} dock on {dock.Display.Id} reserved nothing: the work area is the whole display.");
                log.WriteLine($"PASS Maximized window stops at the {edge} dock on {dock.Display.Id} (dock reserves: {reserves}).");
            }
            finally { test.Close(); }
        }
    }
}
