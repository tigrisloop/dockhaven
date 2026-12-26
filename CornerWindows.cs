using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

internal enum ScreenCorner { TopLeft, TopRight, BottomLeft, BottomRight }

internal static class CornerGeometry
{
    internal static int Pixels(double radius, uint dpi) => Math.Max(1, (int)Math.Round(radius * dpi / 96, MidpointRounding.AwayFromZero));

    /// <summary>The window of one corner, in screen pixels, on a display given by its whole area (not the work area).</summary>
    internal static Int32Rect Place(Int32Rect screen, ScreenCorner corner, double radius, uint dpi)
    {
        var size = Math.Max(1, Math.Min(Pixels(radius, dpi), Math.Min(screen.Width, screen.Height) / 2));
        var x = corner is ScreenCorner.TopLeft or ScreenCorner.BottomLeft ? screen.X : screen.X + screen.Width - size;
        var y = corner is ScreenCorner.TopLeft or ScreenCorner.TopRight ? screen.Y : screen.Y + screen.Height - size;
        return new(x, y, size, size);
    }

    /// <summary>The part of the unit square outside the quarter circle: what is black in that corner.</summary>
    internal static Geometry Shape(ScreenCorner corner)
    {
        var shape = Geometry.Parse("M0,0 L1,0 A1,1 0 0 0 0,1 Z").Clone();
        shape.Transform = new ScaleTransform(corner is ScreenCorner.TopRight or ScreenCorner.BottomRight ? -1 : 1,
            corner is ScreenCorner.BottomLeft or ScreenCorner.BottomRight ? -1 : 1, 0.5, 0.5);
        shape.Freeze();
        return shape;
    }
}

/// <summary>
/// Rounded screen corners: four tiny black windows on every display that are topmost, click-through and never focused, and are left out
/// of screenshots. Off, there is nothing: no window, no timer, no listener. On, one timer asks whether a full-screen app is in front
/// (Windows has no event for every kind of them) and keeps the corners on top. It goes on while they are hidden for such an app, and
/// stops while the session is locked or the display is off.
/// </summary>
internal sealed class CornerWindows : IDisposable
{
    internal const string WindowTitle = "Dockhaven Screen Corner";

    private readonly Dispatcher _dispatcher;
    private readonly Func<IReadOnlyList<(Int32Rect Bounds, uint Dpi)>> _screens;
    private readonly Func<bool> _fullScreen, _paused;
    private readonly Action<nint>? _created;
    private readonly DispatcherTimer _timer;
    private readonly List<Window> _windows = [];
    private ScreenCornersSettings? _on;
    private bool _queued, _closing, _closingOne;

    internal CornerWindows(Dispatcher dispatcher, Func<IReadOnlyList<(Int32Rect Bounds, uint Dpi)>>? screens = null,
        Func<bool>? fullScreen = null, Func<bool>? paused = null, Action<nint>? created = null)
    {
        _dispatcher = dispatcher;
        _screens = screens ?? ReadScreens;
        _fullScreen = fullScreen ?? FullScreen.AppInFront;
        _paused = paused ?? (() => SessionPause.Paused);
        _created = created;
        _timer = new(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Tick();
        _timer.Stop(); // the constructor with a dispatcher does not start it; said here so it stays that way
    }

    internal bool Running => _timer.IsEnabled;

    internal void Apply(ScreenCornersSettings? settings)
    {
        var on = settings is { Enabled: true } ? settings : null;
        if (on == _on) return;
        if (on is null) { Off(); return; }
        if (_on is null) SessionPause.Changed += OnPauseChanged;
        _on = on;
        PauseChanged();
    }

    /// <summary>The session was locked or unlocked, or the display went off or came on.</summary>
    internal void PauseChanged()
    {
        if (_on is null) return;
        if (_paused()) { _timer.Stop(); return; }
        _timer.Start();
        Layout();
    }

    /// <summary>Hides the corners for a full-screen app, shows them otherwise, and puts them on top again without the focus.</summary>
    internal void Tick()
    {
        if (_on is null) return;
        // With no display there is no window left to hear one coming back.
        if (_windows.Count == 0 && _screens().Count > 0) { Layout(); return; }
        var covered = _fullScreen();
        for (var i = 0; i < _windows.Count; i++)
        {
            var window = _windows[i];
            if (covered) { if (window.IsVisible) window.Hide(); continue; }
            if (!window.IsVisible)
            {
                window.Show();
                Place(); // Show must not move it
            }
            SetWindowPos(Displays.Handle(window), -1 /* HWND_TOPMOST */, 0, 0, 0, 0, 0x0213 /* NOSIZE NOMOVE NOACTIVATE NOOWNERZORDER */);
        }
    }

    /// <summary>One window for each corner of each display, in its place.</summary>
    private void Layout()
    {
        if (_on is null) return;
        var count = _screens().Count * 4;
        while (_windows.Count > count) Close(_windows.Count - 1);
        while (_windows.Count < count) _windows.Add(Create((ScreenCorner)(_windows.Count % 4)));
        Place();
        Tick();
    }

    private void Place()
    {
        var screens = _screens();
        for (var i = 0; i < _windows.Count && i / 4 < screens.Count; i++)
        {
            var (bounds, dpi) = screens[i / 4];
            Displays.Move(Displays.Handle(_windows[i]), CornerGeometry.Place(bounds, (ScreenCorner)(i % 4), _on!.Radius, dpi));
        }
    }

    private Window Create(ScreenCorner corner)
    {
        var window = new Window
        {
            Title = WindowTitle, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true,
            Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, Topmost = true, IsHitTestVisible = false,
            Focusable = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Content = new Path { Data = CornerGeometry.Shape(corner), Fill = Brushes.Black, Stretch = Stretch.Fill }
        };
        MinimizeGuard.Watch(window, Later);
        // Another program may ask every window of Dockhaven to close; a closed one could not be shown again.
        window.Closing += (_, e) => e.Cancel = !_closingOne;
        var handle = new WindowInteropHelper(window).EnsureHandle();
        // Click-through for every program, never active, and not in Alt+Tab.
        SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x20 /* TRANSPARENT */ | 0x80 /* TOOLWINDOW */ | 0x08000000 /* NOACTIVATE */);
        // Before Windows 10 2004 this value means "black in a capture", which for a black corner looks the same as visible.
        if (!SetWindowDisplayAffinity(handle, 0x11 /* WDA_EXCLUDEFROMCAPTURE */))
            AppLog.Write($"Screen corners can appear in screenshots: Windows refused to leave them out (error {Marshal.GetLastWin32Error()}).");
        HwndSource.FromHwnd(handle)!.AddHook((nint _, int message, nint _, nint _, ref bool _) =>
        {
            if (message is 0x007E /* WM_DISPLAYCHANGE */ or 0x02E0 /* WM_DPICHANGED */) Later();
            return 0;
        });
        _created?.Invoke(handle);
        return window;
    }

    /// <summary>After the message has been handled (WPF resizes a window for a new DPI itself), and once for all windows that heard it.</summary>
    private void Later()
    {
        if (_queued || _closing) return;
        _queued = true;
        _dispatcher.BeginInvoke(() => { _queued = false; Layout(); });
    }

    private void OnPauseChanged() => _dispatcher.BeginInvoke(PauseChanged);

    private void Close(int index)
    {
        _closingOne = true;
        _windows[index].Close();
        _closingOne = false;
        _windows.RemoveAt(index);
    }

    private void Off()
    {
        if (_on is null) return;
        _on = null;
        SessionPause.Changed -= OnPauseChanged;
        _timer.Stop();
        while (_windows.Count > 0) Close(_windows.Count - 1);
    }

    public void Dispose()
    {
        _closing = true;
        Off();
    }

    private static IReadOnlyList<(Int32Rect Bounds, uint Dpi)> ReadScreens()
    {
        var screens = new List<(Int32Rect, uint)>();
        foreach (var display in Displays.Read())
            if (Displays.TryGetAreas(display.Handle, out var bounds, out _)) screens.Add((bounds, Displays.DpiAt(bounds.X, bounds.Y)));
        return screens;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint window, int index, int value);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowDisplayAffinity(nint window, uint affinity);
}
