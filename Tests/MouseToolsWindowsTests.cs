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
            Assert.Equal((find, hide), PowerToys.MouseTools(folder.FullName, () => true));
            if (settings is not null) Assert.Equal(settings, File.ReadAllText(Path.Combine(folder.FullName, "settings.json"))); // read only
        }
        finally { folder.Delete(true); }
    }

    /// <summary>PowerToys closed or removed leaves its settings behind: they count only while it runs.</summary>
    [Fact]
    public void PowerToysThatDoesNotRunHasNoToolOn()
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-powertoys-");
        try
        {
            var settings = Path.Combine(folder.FullName, "settings.json");
            var asked = 0;
            bool Running() { asked++; return false; }
            File.WriteAllText(settings, """{"enabled":{}}""");
            Assert.Equal((false, false), PowerToys.MouseTools(folder.FullName, Running));
            Assert.Equal(0, asked); // with neither tool on, the processes are not looked through
            File.WriteAllText(settings, """{"enabled":{"FindMyMouse":true,"AutoHideCursor":true}}""");
            Assert.Equal((false, false), PowerToys.MouseTools(folder.FullName, Running));
            Assert.Equal(1, asked);
            File.WriteAllText(settings, """{"enabled":{"FindMyMouse":true}}""" + new string(' ', 1024 * 1024));
            Assert.Equal((false, false), PowerToys.MouseTools(folder.FullName, () => true)); // no settings file is that large
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void ASwitchOfDesktopIsHeardUntilTheListenerLeaves() => Sta.Run(() =>
    {
        const uint DesktopSwitch = 0x0020; // EVENT_SYSTEM_DESKTOPSWITCH
        var hooks = new List<(uint First, uint Last, uint Flags, WindowEvents.Callback Callback)>();
        var unhooked = 0;
        var events = new WindowEvents((first, last, callback, flags) => { hooks.Add((first, last, flags, callback)); return hooks.Count; }, _ => unhooked++, window => window);
        var heard = 0;
        var listening = MouseTools.WatchSwitches(Dispatcher.CurrentDispatcher, () => heard++, events);
        var hook = Assert.Single(hooks);
        Assert.Equal((DesktopSwitch, DesktopSwitch, 0u), (hook.First, hook.Last, hook.Flags)); // our own windows too
        hook.Callback(1, DesktopSwitch, 0, 0, 0, 0, 0); // Windows names no window for it
        Assert.Equal(1, heard);
        listening.Dispose();
        Assert.Equal(1, unhooked);
    });

    [Theory]
    [InlineData("overview", true)]
    [InlineData("lock", true)]
    [InlineData("quicknote", false)]
    [InlineData("dockkeys", false)]
    [InlineData("profile1", false)]
    public void TheCompactDockRunsNoActionOfTheFullDock(string action, bool compact)
    {
        var full = false;
        var here = MouseTools.InThisDock(() => full);
        Assert.Equal(compact, here(action));
        full = true;
        Assert.True(here(action));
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

    [Fact]
    public void TheRingIsDrawnAroundThePoint() => Sta.Run(() =>
    {
        var picture = MouseHighlightOverlay.Picture(Colors.Orange);
        var area = new Rect(0, 0, MouseHighlightOverlay.Across, MouseHighlightOverlay.Across);
        picture.Measure(area.Size);
        picture.Arrange(area);
        var across = (int)MouseHighlightOverlay.Across;
        var target = new RenderTargetBitmap(across, across, 96, 96, PixelFormats.Pbgra32);
        target.Render(picture);
        var pixel = new byte[4];
        target.CopyPixels(new Int32Rect(across / 2, across / 2, 1, 1), pixel, 4, 0);
        Assert.InRange(pixel[3], 40, 200); // seen through, so what was clicked still shows
        target.CopyPixels(new Int32Rect(across / 2, 1, 1, 1), pixel, 4, 0);
        Assert.Equal(255, pixel[3]); // the edge
    });

    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint window, int index, int value);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Box box);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
