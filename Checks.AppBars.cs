using System.IO;
using System.Windows;

namespace Dockhaven;

internal static partial class Checks
{
    /// <summary>
    /// A window of this program's own, maximized on each display that has a dock, must stop at that dock's strip (and the dock must not
    /// reserve anything on the other displays). Only an own window is moved: no other program's window is touched.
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
            var area = dock.Display.Work;
            var test = new Window { Title = "Dockhaven appbar check", WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, Topmost = false, Left = -20000, Top = 0, Width = 300, Height = 200 };
            test.Show();
            try
            {
                var handle = Displays.Handle(test);
                var unplaced = Displays.TryGetAreas(dock.Display.Handle, out var bounds, out var work);
                if (!unplaced) throw new InvalidOperationException($"Display {dock.Display.Id} could not be read.");
                Displays.Move(handle, new Int32Rect(work.X + 40, work.Y + 40, 400, 300));
                test.WindowState = WindowState.Maximized;
                await Task.Delay(600);
                var maximized = Displays.VisibleBounds(handle);
                var dockBounds = Displays.Bounds(Displays.Handle(dock));
                bool overlaps = maximized.X < dockBounds.X + dockBounds.Width && maximized.X + maximized.Width > dockBounds.X
                    && maximized.Y < dockBounds.Y + dockBounds.Height && maximized.Y + maximized.Height > dockBounds.Y;
                var reserves = dock.ReservesStrip;
                if (reserves && overlaps)
                    throw new InvalidOperationException($"A maximized window runs under the {edge} dock on {dock.Display.Id}: window {maximized.X},{maximized.Y} {maximized.Width}x{maximized.Height}, dock {dockBounds.X},{dockBounds.Y} {dockBounds.Width}x{dockBounds.Height}.");
                var shrunk = work.Width < bounds.Width || work.Height < bounds.Height;
                if (reserves && !shrunk)
                    throw new InvalidOperationException($"The {edge} dock on {dock.Display.Id} reserved nothing: the work area is the whole display.");
                log.WriteLine($"PASS Maximized window stops at the {edge} dock on {dock.Display.Id} (dock reserves: {reserves}).");
            }
            finally { test.Close(); }
            _ = area;
        }
    }
}
