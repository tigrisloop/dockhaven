using System.Diagnostics;
using System.IO;
using System.Windows;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

internal static partial class Checks
{
    /// <summary>Stage mode with two real windows: the front one is centred, the other waits off screen under a thumbnail strip, and leaving puts both back.</summary>
    private static async Task CheckStageMode(App app, TextWriter log)
    {
        var charmap = Path.Combine(Environment.SystemDirectory, "charmap.exe");
        var display = Displays.Read().FirstOrDefault(d => d.Primary);
        if (!File.Exists(charmap) || display.Handle == 0 || app.Tracker.Snapshot.Any(w => w.MatchesTarget(charmap))) { log.WriteLine("SKIP stage mode (no Character Map, no display, or it is already open)."); return; }
        var before = app.Tracker.Snapshot.Select(w => w.Handle).ToHashSet();
        var started = new List<Process>();
        try
        {
            started.Add(Process.Start(new ProcessStartInfo(charmap) { UseShellExecute = true })!);
            started.Add(Process.Start(new ProcessStartInfo("notepad.exe") { UseShellExecute = true })!);
            nint first = 0, second = 0;
            for (var i = 0; i < 60 && (first == 0 || second == 0); i++)
            {
                await Task.Delay(250);
                var fresh = app.Tracker.Snapshot.Where(w => !before.Contains(w.Handle)).ToList();
                first = fresh.FirstOrDefault(w => w.MatchesTarget(charmap))?.Handle ?? 0;
                second = fresh.Where(w => w.Handle != first).Select(w => w.Handle).FirstOrDefault();
            }
            if (first == 0 || second == 0) { log.WriteLine("SKIP stage mode (the two test windows did not open)."); return; }
            Displays.Move(first, new Int32Rect(display.Work.X + 60, display.Work.Y + 60, 700, 500));
            Displays.Move(second, new Int32Rect(display.Work.X + 200, display.Work.Y + 140, 800, 560));
            await Task.Delay(400);
            var firstBefore = Displays.Bounds(first);
            var secondBefore = Displays.Bounds(second);
            NativeWindowTracker.Activate(first);
            await Task.Delay(500);
            var note = StageMode.Shared.Toggle(app);
            await Task.Delay(1200);
            if (!StageMode.Shared.Active) throw new InvalidOperationException("Stage mode did not start: " + note);
            var a = Displays.Bounds(first);
            var b = Displays.Bounds(second);
            var (onStage, parked) = a.X > -20000 ? (a, b) : (b, a); // whichever was in front when the mode started is the one on stage
            var centre = onStage.X + onStage.Width / 2;
            if (parked.X > -20000) throw new InvalidOperationException($"The waiting window is still on screen: {parked.X},{parked.Y} {parked.Width}x{parked.Height} (before {secondBefore.X},{secondBefore.Y} {secondBefore.Width}x{secondBefore.Height}), front {onStage.X},{onStage.Y} {onStage.Width}x{onStage.Height}.");
            if (!app.Windows.OfType<StageStrip>().Any()) throw new InvalidOperationException("The thumbnail strip window was not shown.");
            if (Math.Abs(centre - (display.Work.X + display.Work.Width / 2)) > display.Work.Width / 5) throw new InvalidOperationException($"The front window is not near the middle (centre {centre}).");
            StageMode.Shared.Toggle(app);
            await Task.Delay(800);
            var firstAfter = Displays.Bounds(first);
            var secondAfter = Displays.Bounds(second);
            if (StageMode.Shared.Active || app.Windows.OfType<StageStrip>().Any()) throw new InvalidOperationException("Leaving Stage mode left the mode or the strip behind.");
            if (!Near(firstBefore, firstAfter) || !Near(secondBefore, secondAfter))
                throw new InvalidOperationException($"A window was not put back: {firstBefore} to {firstAfter}, {secondBefore} to {secondAfter}.");
            log.WriteLine("PASS Stage mode centred the front window, parked the other under a thumbnail strip, and leaving put both windows back where they were.");
        }
        finally
        {
            StageMode.Shared.Leave();
            foreach (var window in app.Tracker.Snapshot.Where(w => !before.Contains(w.Handle)).ToArray())
                NativeWindowTracker.RequestClose(window.Handle);
        }

        static bool Near(Int32Rect a, Int32Rect b) => Math.Abs(a.X - b.X) <= 4 && Math.Abs(a.Y - b.Y) <= 4 && Math.Abs(a.Width - b.Width) <= 4 && Math.Abs(a.Height - b.Height) <= 4;
    }
}
