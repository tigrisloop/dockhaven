using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;

namespace Dockhaven;

internal static partial class Checks
{
    private static MainWindow? _shotsDock;

    /// <summary>
    /// Draws Dockhaven's own windows to PNG files (only its own visuals, never the screen) when DOCKHAVEN_SHOTS names a folder:
    /// the dock with each running mark style, spacers, a separator and recent apps; Theme Studio; the options panel.
    /// </summary>
    private static async Task CheckShots(App app, MainWindow dock, TextWriter log, string tag)
    {
        if (Environment.GetEnvironmentVariable("DOCKHAVEN_SHOTS") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        var charmap = Path.Combine(Environment.SystemDirectory, "charmap.exe");
        var before = app.Tracker.Snapshot.Select(w => w.Handle).ToHashSet();
        var started = new List<Process>();
        try
        {
            if (File.Exists(charmap)) started.Add(Process.Start(new ProcessStartInfo(charmap) { UseShellExecute = true })!);
            started.Add(Process.Start(new ProcessStartInfo("explorer.exe", Environment.GetFolderPath(Environment.SpecialFolder.Windows)) { UseShellExecute = true })!);
            started.Add(Process.Start(new ProcessStartInfo("explorer.exe", Environment.SystemDirectory) { UseShellExecute = true })!);
            await Task.Delay(2500);
            dock.AddLayoutItem(separator: false);
            dock.AddLayoutItem(separator: true);
            dock.AddLayoutItem(separator: false);
            foreach (var style in Enum.GetValues<IndicatorStyle>())
            {
                app.Change(() => app.Prefs.RunningIndicator = style);
                await Task.Delay(700);
                Save(dock.DockSurface, Path.Combine(folder, $"dock-{tag}-{style}.png"), brush: true);
            }
            app.Change(() => { app.Prefs.RecentAppsSection = true; app.Prefs.AppAudioBadge = true; });
            foreach (var window in app.Tracker.Snapshot.Where(w => !before.Contains(w.Handle)).ToList()) NativeWindowTracker.RequestClose(window.Handle);
            await Task.Delay(2500);
            Save(dock.DockSurface, Path.Combine(folder, $"dock-{tag}-recent.png"), brush: true);
            var studio = new ThemeStudioWindow(ThemeFile.From(ThemeStyles.Find("black"))!, _ => { }, () => { }, _ => true);
            await Task.Delay(600);
            if (!studio.IsVisible) throw new InvalidOperationException("The Theme Studio window did not appear.");
            var root = (FrameworkElement)studio.Content;
            if (root.ActualWidth < 10) { root.Measure(new Size(420, double.PositiveInfinity)); root.Arrange(new Rect(0, 0, 420, root.DesiredSize.Height)); }
            Save(root, Path.Combine(folder, $"studio-{tag}.png"));
            studio.Close();
            var panel = new AppOptionsPanel(app) { Width = 520 };
            var holder = new Window { Content = panel, Width = 540, Height = 900, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0 };
            holder.Show();
            await Task.Delay(500);
            panel.Measure(new Size(520, double.PositiveInfinity)); panel.Arrange(new Rect(0, 0, 520, panel.DesiredSize.Height)); panel.UpdateLayout();
            Save(panel, Path.Combine(folder, $"options-{tag}.png"));
            holder.Close();
            log.WriteLine($"PASS Dockhaven's own windows were drawn to PNG files in {folder} ({tag}).");
        }
        finally
        {
            foreach (var window in app.Tracker.Snapshot.Where(w => !before.Contains(w.Handle)).ToList()) NativeWindowTracker.RequestClose(window.Handle);
            await Task.Delay(1500);
            app.Change(() => { app.Prefs.RunningIndicator = IndicatorStyle.Dot; app.Prefs.RecentAppsSection = false; app.Prefs.AppAudioBadge = false; });
        }

        static void Save(FrameworkElement element, string path, bool brush = false)
        {
            element.UpdateLayout();
            if (element.ActualWidth < 10) element.Measure(new Size(520, 2000));
            var width = Math.Max(1, (int)Math.Ceiling(element.ActualWidth));
            var height = Math.Max(1, (int)Math.Ceiling(element.ActualHeight));
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            var back = new DrawingVisual();
            using (var context = back.RenderOpen()) context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x2B, 0x2F, 0x3A)), null, new Rect(0, 0, width, height));
            bitmap.Render(back);
            if (brush)
            {
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen()) context.DrawRectangle(new VisualBrush(element), null, new Rect(0, 0, width, height));
                bitmap.Render(visual);
            }
            else bitmap.Render(element); // the element itself
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(path);
            encoder.Save(file);
        }
    }
}
