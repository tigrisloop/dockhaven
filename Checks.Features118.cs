using System.IO;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

internal static partial class Checks
{
    /// <summary>A real program is opened by a workspace, put where it was saved, left alone when it is already open, and closed again.</summary>
    private static async Task CheckWorkspaces(App app, TextWriter log)
    {
        var exe = Path.Combine(Environment.SystemDirectory, "charmap.exe");
        var display = Displays.Read().FirstOrDefault(d => d.Primary);
        if (!File.Exists(exe) || display.Handle == 0) { log.WriteLine("SKIP workspaces (no Character Map or no display)."); return; }
        if (app.Tracker.Snapshot.Any(w => w.MatchesTarget(exe))) { log.WriteLine("SKIP workspaces (Character Map is already open)."); return; }
        var workspace = new Workspace("aaaaaaaaaaaa", "Check", [new WorkspaceWindow(exe, display.Key, .10, .15, .55, .60)]);
        nint handle = 0;
        try
        {
            var first = await Workspaces.OpenAsync(workspace, false, app.Tracker);
            if (first is not [{ Step: WorkspaceStep.Placed }]) throw new InvalidOperationException("The workspace did not place its program: " + string.Join(", ", first.Select(o => o.Step)));
            handle = app.Tracker.Snapshot.First(w => w.MatchesTarget(exe)).Handle;
            var want = Workspaces.Pixels(workspace.Members[0], display.Work);
            var got = Displays.Bounds(handle);
            if (Math.Abs(got.X - want.X) > 3 || Math.Abs(got.Y - want.Y) > 3 || Math.Abs(got.Width - want.Width) > 3 || Math.Abs(got.Height - want.Height) > 3)
                throw new InvalidOperationException($"The window is at {got.X},{got.Y} {got.Width}x{got.Height}, expected {want.X},{want.Y} {want.Width}x{want.Height}.");
            var again = await Workspaces.OpenAsync(workspace, false, app.Tracker);
            if (again is not [{ Step: WorkspaceStep.AlreadyOpen }]) throw new InvalidOperationException("A program that was already open was started again.");
            var bad = await Workspaces.OpenAsync(new Workspace("bbbbbbbbbbbb", "Bad", [new WorkspaceWindow(@"C:\Windows\System32\no-such-program-1234.exe")]), false, app.Tracker);
            if (bad is not [{ Failed: true }]) throw new InvalidOperationException("A program that does not exist was not reported as failed.");
            log.WriteLine("PASS Workspace opened a real program on its display and place, left it alone when it was already open, and reported a missing program as failed.");
        }
        finally
        {
            foreach (var window in app.Tracker.Snapshot.Where(w => w.MatchesTarget(exe)).ToArray()) NativeWindowTracker.RequestClose(window.Handle);
            for (var i = 0; i < 20 && app.Tracker.Snapshot.Any(w => w.MatchesTarget(exe)); i++) await Task.Delay(250);
        }
    }

    /// <summary>Every built-in 3D scene starts in the real wallpaper window (WebView2, WebGL) and draws a first frame.</summary>
    private static async Task CheckScenes(TextWriter log)
    {
        var drawn = new List<string>();
        try
        {
            foreach (var id in Scenes.Ids)
            {
                LiveWallpaper.Apply(false, null);
                LiveWallpaper.Override = WallpaperKinds.ScenePrefix + id;
                LiveWallpaper.Apply(true, null);
                var shown = false;
                for (var i = 0; i < 80 && !shown; i++) { await Task.Delay(250); shown = LiveWallpaper.FrameShown; }
                if (!shown) throw new InvalidOperationException($"The scene '{id}' never drew a frame in the wallpaper window.");
                drawn.Add(id);
            }
            log.WriteLine($"PASS All {drawn.Count} built-in 3D scenes drew a frame in the real wallpaper window ({string.Join(", ", drawn)}).");
        }
        finally
        {
            LiveWallpaper.Apply(false, null);
            LiveWallpaper.Override = null;
        }
    }
}
