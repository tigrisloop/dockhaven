using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Rounded screen corners: where each window stands, what it draws, and when it is there. Every window is the test's own and cloaked.</summary>
[Collection("UiText")]
public class CornerGeometryTests
{
    [Theory]
    [InlineData(10, 96, 10)]
    [InlineData(10, 120, 13)] // 12.5 rounds up
    [InlineData(10, 144, 15)]
    [InlineData(10, 192, 20)]
    [InlineData(1, 96, 1)]
    [InlineData(100, 240, 250)]
    public void TheRadiusIsScaledByTheDisplaysDpi(int radius, int dpi, int pixels) =>
        Assert.Equal(pixels, CornerGeometry.Pixels(radius, (uint)dpi));

    [Fact]
    public void EachCornerStandsInItsOwnCornerOfTheDisplayAlsoLeftOfAndAboveThePrimary()
    {
        var screen = new Int32Rect(-1920, -200, 1920, 1080);
        Assert.Equal(new Int32Rect(-1920, -200, 15, 15), CornerGeometry.Place(screen, ScreenCorner.TopLeft, 10, 144));
        Assert.Equal(new Int32Rect(-15, -200, 15, 15), CornerGeometry.Place(screen, ScreenCorner.TopRight, 10, 144));
        Assert.Equal(new Int32Rect(-1920, 865, 15, 15), CornerGeometry.Place(screen, ScreenCorner.BottomLeft, 10, 144));
        Assert.Equal(new Int32Rect(-15, 865, 15, 15), CornerGeometry.Place(screen, ScreenCorner.BottomRight, 10, 144));
    }

    [Fact]
    public void CornersNeverMeetOnATinyDisplay() =>
        Assert.Equal(new Int32Rect(0, 0, 100, 100), CornerGeometry.Place(new Int32Rect(0, 0, 320, 200), ScreenCorner.TopLeft, 100, 192));

    [Theory]
    [InlineData((int)ScreenCorner.TopLeft, 0, 0)]
    [InlineData((int)ScreenCorner.TopRight, 1, 0)]
    [InlineData((int)ScreenCorner.BottomLeft, 0, 1)]
    [InlineData((int)ScreenCorner.BottomRight, 1, 1)]
    public void TheShapeIsTheSquareOutsideAQuarterCircle(int corner, int x, int y) => Sta.Run(() =>
    {
        var shape = CornerGeometry.Shape((ScreenCorner)corner);
        // Measured from the display's corner towards the middle of the circle: the arc crosses the diagonal at 0.293.
        bool Filled(double along) => shape.FillContains(new Point(Math.Abs(x - along), Math.Abs(y - along)), 0.0001, ToleranceType.Absolute);
        Assert.True(Filled(0.02));
        Assert.True(Filled(0.28));
        Assert.False(Filled(0.31));
        Assert.False(Filled(0.98));
        Assert.Equal(new Rect(0, 0, 1, 1), shape.Bounds);
    });

    [Fact]
    public void TheFeatureIsOffByDefaultAndAFilesRadiusIsBroughtIntoRange()
    {
        Assert.False(new ScreenCornersSettings().Enabled);
        Assert.InRange(new ScreenCornersSettings().Radius, 1, 100);
        Assert.Equal(1, new ScreenCornersSettings { Radius = -5 }.Clean().Radius);
        Assert.Equal(100, new ScreenCornersSettings { Radius = 5000 }.Clean().Radius);

        var path = Path.Combine(Path.GetTempPath(), "corners-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """{ "ScreenCorners": { "Enabled": true, "Radius": 400 } }""");
            Assert.Equal(new ScreenCornersSettings { Enabled = true, Radius = 100 }, new DockSettingsStore(path).Load().Settings.ScreenCorners);
            File.WriteAllText(path, """{ "Theme": "Dark" }""");
            Assert.Null(new DockSettingsStore(path).Load().Settings.ScreenCorners);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void OffThereIsNoWindowAndNoTimer() => OnCorners(run =>
    {
        run.Corners.Apply(null);
        run.Corners.Apply(new ScreenCornersSettings());
        Assert.Empty(run.Handles);
        Assert.False(run.Corners.Running);
        Assert.Equal(0, run.Asked);
    });

    [Fact]
    public void OnEveryDisplayGetsFourClickThroughWindowsThatNeverTakeTheFocusOrShowInACapture() => OnCorners(run =>
    {
        var foreground = GetForegroundWindow();
        run.Screens = [(new Int32Rect(100, 100, 800, 600), 96u), (new Int32Rect(900, 100, 800, 600), 144u)];
        run.Corners.Apply(On(12));
        Pump();

        Assert.True(run.Corners.Running);
        Assert.Equal(
            new[] { (100, 100, 12), (888, 100, 12), (100, 688, 12), (888, 688, 12), (900, 100, 18), (1682, 100, 18), (900, 682, 18), (1682, 682, 18) },
            run.Live().Select(Placed).ToArray());
        foreach (var handle in run.Live())
        {
            var style = GetWindowLong(handle, -20);
            const int clickThrough = 0x20, layered = 0x80000, noActivate = 0x08000000, toolWindow = 0x80, topmost = 0x8;
            Assert.Equal(clickThrough | layered | noActivate | toolWindow | topmost, style & (clickThrough | layered | noActivate | toolWindow | topmost));
            Assert.True(IsWindowVisible(handle));
            Assert.True(GetWindowDisplayAffinity(handle, out var affinity));
            Assert.Equal(0x11u /* WDA_EXCLUDEFROMCAPTURE */, affinity);
            Assert.True(MinimizeGuard.IsWatching((Window)HwndSource.FromHwnd(handle)!.RootVisual));
        }
        Assert.NotEqual(run.Live()[0], GetForegroundWindow());
        if (foreground != 0) Assert.Equal(foreground, GetForegroundWindow());
    });

    [Fact]
    public void TheyGoBackAboveALaterTopmostWindowWithoutTheFocus() => OnCorners(run =>
    {
        run.Corners.Apply(On(10));
        Pump();
        using var other = new UnseenWindow();
        SetWindowPos(other.Handle, -1 /* HWND_TOPMOST */, 0, 0, 0, 0, 0x0013 /* NOSIZE NOMOVE NOACTIVATE */);
        Assert.False(Above(run.Live()[0], other.Handle));
        var foreground = GetForegroundWindow();

        run.Corners.Tick();

        Assert.All(run.Live(), corner => Assert.True(Above(corner, other.Handle)));
        if (foreground != 0) Assert.Equal(foreground, GetForegroundWindow());
    });

    private static bool Above(nint window, nint other)
    {
        for (var next = GetWindow(window, 2 /* GW_HWNDNEXT */); next != 0; next = GetWindow(next, 2))
            if (next == other) return true;
        return false;
    }

    [Fact]
    public void AFullScreenAppHidesThemAndTheTimerStaysToSeeItLeave() => OnCorners(run =>
    {
        run.FullScreen = true;
        run.Corners.Apply(On(10));
        Pump();
        Assert.True(run.Corners.Running);
        Assert.DoesNotContain(run.Live(), IsWindowVisible);

        run.FullScreen = false;
        run.Corners.Tick();
        Pump();
        Assert.Equal(4, run.Live().Count(IsWindowVisible));

        run.FullScreen = true;
        run.Corners.Tick();
        run.Change(0x007E /* WM_DISPLAYCHANGE */); // a game that changes the resolution must not bring them back
        Pump();
        Assert.DoesNotContain(run.Live(), IsWindowVisible);
        Assert.True(run.Corners.Running);
    });

    [Fact]
    public void ALockedSessionOrADarkDisplayStopsTheTimer() => OnCorners(run =>
    {
        run.Corners.Apply(On(10));
        run.Paused = true;
        run.Corners.PauseChanged();
        Pump();
        Assert.False(run.Corners.Running);

        run.Paused = false;
        run.Corners.PauseChanged();
        Pump();
        Assert.True(run.Corners.Running);
    });

    [Theory]
    [InlineData(0x007E)] // WM_DISPLAYCHANGE
    [InlineData(0x02E0)] // WM_DPICHANGED
    public void ADisplayOrScaleChangePlacesThemAgain(int message) => OnCorners(run =>
    {
        run.Corners.Apply(On(10));
        Pump();
        run.Screens = [(new Int32Rect(200, 150, 640, 480), 192u)];
        run.Change(message);
        Pump();
        Assert.Equal(new[] { (200, 150, 20), (820, 150, 20), (200, 610, 20), (820, 610, 20) }, run.Live().Select(Placed).ToArray());
    });

    [Fact]
    public void AfterAMomentWithoutAnyDisplayTheTimerBringsThemBack() => OnCorners(run =>
    {
        run.Corners.Apply(On(10));
        var screens = run.Screens;
        run.Screens = [];
        run.Change(0x007E);
        Pump();
        Assert.Empty(run.Live()); // no window left to hear that the display is back

        run.Screens = screens;
        run.Corners.Tick();
        Pump();
        Assert.Equal(4, run.Live().Count(IsWindowVisible));
    });

    [Fact]
    public void ANewRadiusMovesTheSameWindowsAndOffClosesThem() => OnCorners(run =>
    {
        run.Corners.Apply(On(10));
        var first = run.Live();
        run.Corners.Apply(On(40));
        Pump();
        Assert.Equal(first, run.Live());
        Assert.Equal((100, 100, 40), Placed(first[0]));

        run.Corners.Apply(new ScreenCornersSettings { Radius = 40 });
        Pump();
        Assert.Empty(run.Live());
        Assert.False(run.Corners.Running);
    });

    [Fact]
    public void AnotherProgramCannotCloseThem() => OnCorners(run =>
    {
        run.Corners.Apply(On(10));
        SendMessage(run.Live()[1], 0x0010 /* WM_CLOSE, as taskkill without /F sends it */, 0, 0);
        Pump();
        run.Corners.Tick();
        Assert.Equal(4, run.Live().Count(IsWindowVisible));
    });

    [Fact]
    public void AMinimizedCornerComesBackToItsPlace() => OnCorners(run =>
    {
        run.Corners.Apply(On(10));
        var corner = run.Live()[3];
        var place = Placed(corner);
        ShowWindow(corner, 7 /* SW_SHOWMINNOACTIVE */);
        Pump();
        Assert.False(IsIconic(corner));
        Assert.Equal(place, Placed(corner));
        Assert.NotEqual(corner, GetForegroundWindow());
    });

    private static ScreenCornersSettings On(int radius) => new() { Enabled = true, Radius = radius };

    private sealed class Run
    {
        public CornerWindows Corners = null!;
        public List<nint> Handles = [];
        public (Int32Rect, uint)[] Screens = [(new Int32Rect(100, 100, 800, 600), 96u)];
        public bool FullScreen, Paused;
        public int Asked;
        public nint[] Live() => Handles.Where(IsWindow).ToArray();
        /// <summary>The message as Windows sends it: a DPI change carries the new DPI and a suggested rectangle, which WPF reads.</summary>
        public void Change(int message)
        {
            var window = Live()[0];
            GetWindowRect(window, out var rect);
            var suggested = Marshal.AllocHGlobal(Marshal.SizeOf<NativeRect>());
            try
            {
                Marshal.StructureToPtr(rect, suggested, false);
                var dpi = (int)GetDpiForWindow(window);
                SendMessage(window, message, dpi << 16 | dpi, suggested);
            }
            finally { Marshal.FreeHGlobal(suggested); }
        }
    }

    private static void OnCorners(Action<Run> body) => Sta.Run(() =>
    {
        var run = new Run();
        using var corners = new CornerWindows(Dispatcher.CurrentDispatcher, () => run.Screens, () => { run.Asked++; return run.FullScreen; }, () => run.Paused,
            handle =>
            {
                var cloak = 1;
                Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(handle, 13 /* DWMWA_CLOAK */, ref cloak, sizeof(int)));
                run.Handles.Add(handle);
            });
        run.Corners = corners;
        try { body(run); }
        finally
        {
            corners.Dispose();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static (int, int, int) Placed(nint window)
    {
        GetWindowRect(window, out var r);
        Assert.Equal(r.Right - r.Left, r.Bottom - r.Top);
        return (r.Left, r.Top, r.Right - r.Left);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out NativeRect rect);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(nint window, out uint affinity);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
