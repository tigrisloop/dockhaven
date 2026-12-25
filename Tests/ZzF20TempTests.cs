using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

[Collection("UiText")]
public class ZzF20TempTests
{
    private static readonly string Out = Environment.GetEnvironmentVariable("F20_OUT")!;

    [Fact]
    public void Render() => Sta.Run(() =>
    {
        var app = TestApplication.Ensure();
        PendingTexts.Use("en");
        var sheet = new Canvas { Width = 400, Height = 100, Background = Brushes.SteelBlue };
        var i = 0;
        foreach (var corner in new[] { Corner.TopLeft, Corner.TopRight, Corner.BottomLeft, Corner.BottomRight })
        {
            var tile = QuickNoteCorner.Tile(corner, false, () => { });
            Canvas.SetLeft(tile, 20 + i++ * 90);
            Canvas.SetTop(tile, 20);
            sheet.Children.Add(tile);
        }
        sheet.Measure(new Size(400, 100));
        sheet.Arrange(new Rect(0, 0, 400, 100));
        sheet.UpdateLayout();
        var bitmap = new RenderTargetBitmap(800, 200, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(sheet);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(Out, "tile.png"));
        png.Save(file);
    });

    [Fact]
    public void Cost() => Sta.Run(() =>
    {
        var preferences = new ApplicationPreferences(new DockSettingsStore());
        using var host = new HotCornerHost(preferences);
        typeof(HotCornerHost).GetField("_settings", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(host, new HotCornerSettings(true, TopLeft: "quicknote"));
        var tick = typeof(HotCornerHost).GetMethod("Tick", BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate<Action>(host);
        tick();
        var lines = new List<string>();
        void Time(string name, int count, Action body)
        {
            var process = Process.GetCurrentProcess();
            var cpu = process.TotalProcessorTime;
            var watch = Stopwatch.StartNew();
            for (var n = 0; n < count; n++) body();
            watch.Stop();
            process.Refresh();
            lines.Add($"{name}: {watch.Elapsed.TotalMicroseconds / count:0.00} us wall, {(process.TotalProcessorTime - cpu).TotalMicroseconds / count:0.00} us CPU per call ({count} calls)");
        }
        foreach (var every in new[] { 0, 200, 50, 0, 200, 50 })
        {
            var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
                { Interval = TimeSpan.FromMilliseconds(every == 0 ? 1000000 : every) };
            var count = 0;
            timer.Tick += (_, _) => { tick(); count++; };
            var frame = new System.Windows.Threading.DispatcherFrame();
            var end = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
            end.Tick += (_, _) => { end.Stop(); frame.Continue = false; };
            var process = Process.GetCurrentProcess();
            process.Refresh();
            var cpu = process.TotalProcessorTime;
            timer.Start(); end.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            timer.Stop();
            process.Refresh();
            lines.Add($"timer {(every == 0 ? "off" : every + " ms")}: {(process.TotalProcessorTime - cpu).TotalMilliseconds:0} ms CPU in 60 s, {count} ticks");
        }
        File.WriteAllLines(Path.Combine(Out, "cost.txt"), lines);
    });
}
