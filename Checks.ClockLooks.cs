using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven;

internal static partial class Checks
{
    /// <summary>
    /// Every clock look, in light and dark, at 100% and 150% scale, the smallest and largest size, with 12-hour time and seconds (the widest case):
    /// each must fit the tile (its width, and the dock's 44-pixel height) and is saved as a PNG for a look by eye.
    /// </summary>
    private static async Task CheckClockLooks(App app, TextWriter log, string output)
    {
        var saved = app.FeaturePreferences.Current;
        var folder = Path.Combine(output, "clock-looks");
        Directory.CreateDirectory(folder);
        var now = new DateTime(2026, 12, 20, 17, 48, 36);
        try
        {
            foreach (var theme in new[] { Models.AppTheme.Light, Models.AppTheme.Dark })
            {
                ThemeManager.Apply(theme, style: ThemeStyles.Glass);
                await Task.Delay(200);
                foreach (var look in ClockLooks.All.Skip(1))
                foreach (var size in new[] { 80, 120 })
                foreach (var scale in new[] { 1.0, 1.5 })
                {
                    var options = new ClockLooks.Options(look, "", size, "default", true, Use12: true, Seconds: true);
                    var view = new ClockLookView();
                    view.Apply(options, now, animate: false);
                    var width = ClockLooks.TileWidth(look, size, true, true);
                    var tile = new Border { Width = width, Height = 44, CornerRadius = new CornerRadius(10), Padding = new Thickness(7, 0, 7, 0), Child = view };
                    tile.SetResourceReference(Border.BackgroundProperty, "WidgetTileFill");
                    tile.Measure(new Size(width, 44));
                    tile.Arrange(new Rect(0, 0, width, 44));
                    tile.UpdateLayout();
                    if (view.ActualWidth > width - 4 || view.ActualHeight > 44)
                        throw new InvalidOperationException($"Clock look {look} at {size}% does not fit its tile in {theme}: {view.ActualWidth:0}x{view.ActualHeight:0} in {width:0}x44.");
                    var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(44 * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                    bitmap.Render(tile);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(folder, $"{look}-{theme}-{size}-{scale * 100:0}.png"));
                    encoder.Save(file);
                }
                log.WriteLine($"PASS every clock look fits its tile and was drawn in {theme} at 100% and 150%.");
            }
        }
        finally
        {
            app.FeaturePreferences.Reapply();
        }
    }
}
