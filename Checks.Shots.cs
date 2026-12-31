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

    private static async Task CheckSettingsDesign(App app, TextWriter log, string output)
    {
        var saved = app.FeaturePreferences.Current;
        try
        {
            foreach (var theme in new[] { Models.AppTheme.Light, Models.AppTheme.Dark })
            {
                var language = theme == Models.AppTheme.Light ? Models.AppLanguage.English : Models.AppLanguage.Arabic;
                UiText.Current.SetLanguage(language);
                ThemeManager.Apply(theme, style: ThemeStyles.Glass);
                var settings = new SettingsWindow(app.FeaturePreferences) { ShowActivated = false, ShowInTaskbar = false };
                try
                {
                    settings.Show();
                    settings.SelectLanguage(language);
                    if (settings.FindName("LanguageBox") is not ComboBox languages
                        || languages.Items.Count != UiText.Languages.Count || !Equals(languages.SelectedValue, language))
                        throw new InvalidOperationException("The language dropdown did not select the requested language.");
                    if (settings.FindName("SettingsTabs") is TabControl tabs)
                    {
                        var languageTab = tabs.Items.OfType<TabItem>().FirstOrDefault(tab => tab.Header?.ToString() == UiText.Get("Appearance"));
                        if (languageTab is not null) tabs.SelectedItem = languageTab;
                    }
                    await Task.Delay(350);
                    if (!Equals(languages.SelectionBoxItem, UiText.Languages[language].Name))
                        throw new InvalidOperationException("The language dropdown displayed an internal data value.");
                    var frame = (FrameworkElement)settings.Content;
                    var bitmap = new RenderTargetBitmap((int)frame.ActualWidth, (int)frame.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(frame);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(output, $"settings-{theme}.png"));
                    encoder.Save(file);
                    log.WriteLine($"PASS Settings rendered in {theme}, language dropdown selected {language}.");
                }
                finally { settings.CloseForShutdown(); }
            }
        }
        finally
        {
            UiText.Current.SetLanguage(saved.Language);
            app.FeaturePreferences.Reapply();
        }
    }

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
            // The dock on every edge, with its running marks: the layout is turned to the edge, the marks stay on the screen-edge side.
            var savedFeatures = app.FeaturePreferences.Current;
            app.Change(() => app.Prefs.RunningIndicator = IndicatorStyle.Dot);   // the loop above ended on "None"
            try
            {
                foreach (var edge in new[] { Models.DockEdge.Top, Models.DockEdge.Left, Models.DockEdge.Right })
                {
                    app.FeaturePreferences.Save(savedFeatures with { Edge = edge });
                    await Task.Delay(900);
                    Save(dock.DockSurface, Path.Combine(folder, $"dock-{tag}-edge-{edge}.png"), brush: true);
                    // As it stands on the screen: the whole turned layout, icons upright, marks on the screen-edge side.
                    log.WriteLine($"INFO edge {edge}: window at {dock.Left:0},{dock.Top:0} size {dock.ActualWidth:0}x{dock.ActualHeight:0}, visible {dock.IsVisible}, surface {dock.DockSurface.ActualWidth:0}x{dock.DockSurface.ActualHeight:0}, host {((FrameworkElement)dock.FindName("DockHost")).ActualWidth:0}x{((FrameworkElement)dock.FindName("DockHost")).ActualHeight:0}");
                    // What is really on the screen, as Windows composes it (the dock window is layered, so CAPTUREBLT).
                    var bounds = Displays.Bounds(new System.Windows.Interop.WindowInteropHelper(dock).Handle);
                    if (bounds.Width > 0 && Widgets.ColorPickerOverlay.Capture(bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x40CC0020) is { } grab)
                    {
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(grab));
                        using var file = File.Create(Path.Combine(folder, $"dock-{tag}-edge-{edge}-screen.png"));
                        encoder.Save(file);
                    }
                }
            }
            finally { app.FeaturePreferences.Save(savedFeatures); }
            await Task.Delay(500);
            app.Change(() => { app.Prefs.RecentAppsSection = true; });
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
            var panel = new AppOptionsPanel(app, AppOptionsPanel.Section.Dock) { Width = 520 };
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
            app.Change(() => { app.Prefs.RunningIndicator = IndicatorStyle.Dot; app.Prefs.RecentAppsSection = false; });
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
