using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>The parts of the mouse tools that meet Windows without changing anything of this PC: windows far off the screen and a made-up PowerToys folder.</summary>
public class MouseToolsWindowsTests
{
    private const int Style = -20, Transparent = 0x20, ToolWindow = 0x80, NoActivate = 0x08000000;

    [Theory]
    [InlineData("""{"enabled":{"FindMyMouse":true,"AutoHideCursor":false}}""", true, false)]
    [InlineData("""{"startup":true,"enabled":{"AutoHideCursor":true,"FindMyMouse":false}}""", false, true)]
    [InlineData("""{"enabled":{}}""", false, false)]
    [InlineData("""{"enabled":[true]}""", false, false)]
    [InlineData("""{"enabled":{"FindMyMouse":"yes"}}""", false, false)]
    [InlineData("not json", false, false)]
    [InlineData(null, false, false)]
    public void PowerToysSaysWhichOfItsToolsAreOn(string? settings, bool find, bool hide)
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-powertoys-");
        try
        {
            if (settings is not null) File.WriteAllText(Path.Combine(folder.FullName, "settings.json"), settings);
            Assert.Equal((find, hide), PowerToys.MouseTools(folder.FullName));
            if (settings is not null) Assert.Equal(settings, File.ReadAllText(Path.Combine(folder.FullName, "settings.json"))); // read only
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void OwnWindowUnderThePointIsSeenAsThePointerWouldSeeIt() => Sta.Run(() =>
    {
        using var source = new HwndSource(new HwndSourceParameters("own window test")
        {
            WindowStyle = unchecked((int)0x90000000) /* popup, visible */, ExtendedWindowStyle = ToolWindow | NoActivate,
            PositionX = -7700, PositionY = -7700, Width = 300, Height = 200
        });
        Assert.True(MouseTools.IsOwnWindowAt(-7600, -7600));
        Assert.False(MouseTools.IsOwnWindowAt(-7300, -7600));
        var cloak = 1;
        Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(source.Handle, 13 /* DWMWA_CLOAK */, ref cloak, sizeof(int)));
        Assert.False(MouseTools.IsOwnWindowAt(-7600, -7600));
        cloak = 0;
        Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(source.Handle, 13, ref cloak, sizeof(int)));
        SetWindowLong(source.Handle, Style, GetWindowLong(source.Handle, Style) | Transparent | 0x80000 /* layered */);
        Assert.False(MouseTools.IsOwnWindowAt(-7600, -7600)); // click-through: a click goes to what is below
    });

    [Fact]
    public void TheRingSitsOnThePointLetsClicksThroughAndGoesAway() => Sta.Run(() =>
    {
        var made = new List<nint>();
        using var ring = new MouseHighlightOverlay(made.Add);
        ring.Show(-7000, -7000, Colors.Orange);
        var handle = Assert.Single(made);
        Assert.True(IsWindowVisible(handle));
        var style = GetWindowLong(handle, Style);
        Assert.Equal(Transparent | ToolWindow | NoActivate, style & (Transparent | ToolWindow | NoActivate));
        Assert.True(GetWindowRect(handle, out var box));
        Assert.InRange((box.Left + box.Right) / 2, -7001, -6999);
        Assert.InRange((box.Top + box.Bottom) / 2, -7001, -6999);

        var frame = new DispatcherFrame();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => { if (!IsWindowVisible(handle) || watch.Elapsed > TimeSpan.FromSeconds(5)) frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Assert.False(IsWindowVisible(handle));

        ring.Show(-7100, -7000, Colors.DodgerBlue);
        Assert.Single(made); // the same window again
        Assert.True(IsWindowVisible(handle));
        ring.Dispose();
        Assert.False(IsWindow(handle));
    });

    /// <summary>Renders the two rings at their fullest to a PNG, to be looked at: set F16_SHOTS to a folder.</summary>
    [Fact]
    public void RingPicture() => Sta.Run(() =>
    {
        var shots = Environment.GetEnvironmentVariable("F16_SHOTS");
        var page = new DrawingVisual();
        using (var dc = page.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 100, 100));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(32, 32, 32)), null, new Rect(100, 0, 100, 100));
            var x = 0;
            foreach (var colour in new[] { Colors.Orange, Colors.DodgerBlue })
            {
                var picture = MouseHighlightOverlay.Picture(colour);
                picture.Measure(new Size(MouseHighlightOverlay.Across, MouseHighlightOverlay.Across));
                picture.Arrange(new Rect(0, 0, MouseHighlightOverlay.Across, MouseHighlightOverlay.Across));
                dc.DrawRectangle(new VisualBrush(picture), null, new Rect(26 + x, 26, MouseHighlightOverlay.Across, MouseHighlightOverlay.Across));
                x += 100;
            }
        }
        var target = new RenderTargetBitmap(600, 300, 288, 288, PixelFormats.Pbgra32);
        target.Render(page);
        var pixel = new byte[4];
        target.CopyPixels(new Int32Rect(150, 150, 1, 1), pixel, 4, 0);
        Assert.NotEqual(new byte[] { 255, 255, 255, 255 }, pixel); // something is drawn at the point
        if (shots is null) return;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using var file = File.Create(Path.Combine(shots, "rings.png"));
        encoder.Save(file);
    });

    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint window, int index, int value);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Box box);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
