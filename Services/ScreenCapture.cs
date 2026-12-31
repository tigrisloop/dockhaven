using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Dockhaven.Services;

/// <summary>
/// The one way to choose a part of the screen: every monitor is frozen as a picture and the user drags over the part wanted, or clicks
/// a window (<see cref="PickWindow"/>); the whole screen needs no choosing (<see cref="PickScreen"/>). It is a normal copy of the screen. The picture stays in memory: nothing here saves it, logs it or puts it on the clipboard.
/// </summary>
internal static class ScreenCapture
{
    private static bool _active;

    /// <summary>
    /// Lets the person drag over a part of the screen and hands the picture to <paramref name="use"/>. The default value when nothing
    /// was chosen or a selection is already open (it stays open until <paramref name="use"/> ends). <paramref name="hint"/> is shown on
    /// the picker and is its Narrator name; <paramref name="delayMs"/> lets a window that is closing fade out first. Call it on the
    /// window thread. <paramref name="pick"/> says what is chosen: a dragged part without it, <see cref="PickWindow"/>,
    /// <see cref="PickScreen"/>, or a made-up picture in tests.
    /// </summary>
    internal static async Task<T?> RegionAsync<T>(string hint, int delayMs, Func<BitmapSource, Task<T>> use, Func<string, Task<BitmapSource?>>? pick = null)
    {
        if (_active) return default;
        _active = true;
        try
        {
            if (delayMs > 0) await Task.Delay(delayMs);
            return await (pick ?? Pick)(hint) is { } picture ? await use(picture) : default;
        }
        finally { _active = false; }
    }

    /// <summary>
    /// The same picker, asked only for the place (picture in picture): the chosen rectangle in screen pixels, or null when nothing
    /// was chosen, a selection is already open, or it failed. <paramref name="hint"/> and <paramref name="delayMs"/> are as above.
    /// </summary>
    internal static async Task<Int32Rect?> PickAreaAsync(string hint, int delayMs = 0, Func<string, Task<Int32Rect?>>? pick = null)
    {
        if (_active) return null;
        _active = true;
        try
        {
            if (delayMs > 0) await Task.Delay(delayMs);
            return await (pick ?? PickPlace)(hint);
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            AppLog.Write($"Screen area: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
        finally { _active = false; }
    }

    private static async Task<Int32Rect?> PickPlace(string hint) => (await Pick(hint, null, FreezeMonitors()))?.Place;

    // ---- choosing the part of the screen ----

    internal sealed record VisibleWindow(nint Handle, uint Thread, uint Process, Int32Rect Bounds, string Title = "");
    internal sealed record WindowSlice(VisibleWindow Window, Int32Rect Area);
    internal sealed record Picked(BitmapSource Shot, Int32Rect Area, WindowTarget? Target = null, Int32Rect Place = default);

    internal sealed record WindowTarget(nint Handle, uint Thread, uint Process, Int32Rect Bounds, Int32Rect Display, Int32Rect Viewport, int X, int Y);

    private static async Task<BitmapSource?> Pick(string hint) =>
        await Pick(hint, null, FreezeMonitors()) is { } chosen ? Own(chosen.Shot, chosen.Area) : null;

    /// <summary>
    /// The dragged part, for a caller that must know what was on the screen: <paramref name="taken"/> gets the chosen place and the
    /// windows that were there while the picture was taken.
    /// </summary>
    internal static async Task<BitmapSource?> PickArea(string hint, Action<Int32Rect, IReadOnlyList<VisibleWindow>> taken)
    {
        var present = Present();
        var shots = FreezeMonitors(() => present.AddRange(Present()));
        if (await Pick(hint, null, shots) is not { } chosen) return null;
        taken(chosen.Place, present);
        return Own(chosen.Shot, chosen.Area);
    }

    /// <summary>
    /// Everything that may be drawn on the screen: the windows that can be chosen, the click-through ones, and the app inside a Store
    /// app's frame.
    /// </summary>
    internal static List<VisibleWindow> Present() => Windows(all: true);

    /// <summary>
    /// The person clicks a window, or reaches it with Tab and Enter: the picture is that part of the frozen screen.
    /// <paramref name="warn"/> gets the text keys of <see cref="WindowWarnings"/> for the chosen window, <paramref name="taken"/>
    /// what <see cref="PickArea"/> says.
    /// </summary>
    internal static async Task<BitmapSource?> PickWindow(string hint, Action<IReadOnlyList<string>> warn,
        Action<Int32Rect, IReadOnlyList<VisibleWindow>>? taken = null)
    {
        var present = taken is null ? null : Present();
        // Listed around every copy: a window can come between the list and the picture.
        var seen = new List<IReadOnlyList<VisibleWindow>> { Windows() };
        var shots = FreezeMonitors(() =>
        {
            seen.Add(Windows());
            present?.AddRange(Present());
        });
        if (await Pick(hint, seen[0], shots) is not { Target: { } chosen } picked) return null;
        warn(WindowWarnings(seen[0].First(w => w.Handle == chosen.Handle), chosen.Display, seen, (uint)Environment.ProcessId));
        taken?.Invoke(chosen.Viewport, present!);
        return Own(picked.Shot, picked.Area);
    }

    /// <summary>Uses the same picker to identify a live scrolling target. Only the picker itself runs on the window thread.</summary>
    internal static async Task<WindowTarget?> PickScrollWindow(string hint)
    {
        var (windows, shots) = await Task.Run(() => (Windows(), FreezeMonitors()));
        if (SessionPause.Paused) return null;
        return (await Pick(hint, windows, shots))?.Target;
    }

    /// <summary>The whole of the monitor under the pointer; nothing to choose.</summary>
    internal static Task<BitmapSource?> PickScreen(string hint, Action<Int32Rect, IReadOnlyList<VisibleWindow>>? taken)
    {
        GetCursorPos(out var at);
        var monitors = Monitors();
        var under = monitors.FindIndex(m => at.X >= m.X && at.Y >= m.Y && at.X < m.X + m.Width && at.Y < m.Y + m.Height);
        if (monitors.Count == 0) return Task.FromResult<BitmapSource?>(null);
        var monitor = monitors[Math.Max(0, under)];
        var present = taken is null ? null : Present();
        var picture = Capture(monitor);
        if (picture is not null && present is not null)
        {
            present.AddRange(Present());
            taken!(monitor.Bounds, present);
        }
        return Task.FromResult(picture);
    }

    private static Task<Picked?> Pick(string hint, IReadOnlyList<VisibleWindow>? windows, IReadOnlyList<(Monitor Monitor, BitmapSource Shot)> shots)
    {
        var choice = new Choice<Picked>();
        var pickers = new List<RegionPicker>();
        // Tab past a picker's last window goes on to the next monitor that has one.
        void Onwards(RegionPicker from, int step)
        {
            var at = pickers.IndexOf(from);
            for (var i = 1; i <= pickers.Count; i++)
                if (pickers[((at + i * step) % pickers.Count + pickers.Count) % pickers.Count] is var next && next.Enter(step)) return;
        }
        foreach (var (monitor, shot) in shots)
        {
            var here = windows?.Select(w => OnMonitor(w.Bounds, monitor.Bounds) is { } area ? new WindowSlice(w, area) : null)
                .OfType<WindowSlice>().ToArray();
            pickers.Add(new RegionPicker(monitor, shot, hint, choice.Finish, here, Onwards));
            choice.Add(pickers[^1]);
        }
        if (pickers.Count == 0) return Task.FromResult<Picked?>(null);
        foreach (var picker in pickers) picker.Show();
        // The picker on the monitor under the pointer takes the keyboard (Esc); the others still take the mouse.
        GetCursorPos(out var at);
        (pickers.FirstOrDefault(p => p.Contains(at.X, at.Y)) ?? pickers[0]).Activate();
        return choice.Made;
    }

    // ---- the rectangle ----

    /// <summary>
    /// A drag from one corner to another, in the picker's own units, as a pixel rectangle of its picture: any direction, kept inside
    /// the picture, null when it is smaller than <paramref name="minimum"/> pixels either way (a click, not a selection).
    /// </summary>
    internal static Int32Rect? Selection(Point from, Point to, double scaleX, double scaleY, int pixelWidth, int pixelHeight, int minimum = 8)
    {
        if (!double.IsFinite(from.X + from.Y + to.X + to.Y) || scaleX <= 0 || scaleY <= 0 || pixelWidth <= 0 || pixelHeight <= 0) return null;
        var left = (int)Math.Floor(Math.Clamp(Math.Min(from.X, to.X) * scaleX, 0, pixelWidth));
        var top = (int)Math.Floor(Math.Clamp(Math.Min(from.Y, to.Y) * scaleY, 0, pixelHeight));
        var right = (int)Math.Ceiling(Math.Clamp(Math.Max(from.X, to.X) * scaleX, 0, pixelWidth));
        var bottom = (int)Math.Ceiling(Math.Clamp(Math.Max(from.Y, to.Y) * scaleY, 0, pixelHeight));
        return right - left < minimum || bottom - top < minimum ? null : new Int32Rect(left, top, right - left, bottom - top);
    }

    /// <summary>The first of these rectangles, the one on top first, that holds the pixel; -1 when none does.</summary>
    internal static int WindowAt(IReadOnlyList<Int32Rect> topFirst, int x, int y)
    {
        for (var i = 0; i < topFirst.Count; i++)
            if (x >= topFirst[i].X && y >= topFirst[i].Y && x < topFirst[i].X + topFirst[i].Width && y < topFirst[i].Y + topFirst[i].Height) return i;
        return -1;
    }

    /// <summary>The part of a window on a monitor, counted from the monitor's corner; null when there is too little to choose.</summary>
    internal static Int32Rect? OnMonitor(Int32Rect window, Int32Rect monitor, int minimum = 8)
    {
        if (window.IsEmpty) return null;
        int left = Math.Max(window.X, monitor.X), top = Math.Max(window.Y, monitor.Y);
        int right = Math.Min(window.X + window.Width, monitor.X + monitor.Width), bottom = Math.Min(window.Y + window.Height, monitor.Y + monitor.Height);
        return right - left < minimum || bottom - top < minimum ? null : new Int32Rect(left - monitor.X, top - monitor.Y, right - left, bottom - top);
    }

    /// <summary>Where the windows that can be seen are, the one on top first. Click-through overlays and the desktop are not windows to choose.</summary>
    private static List<VisibleWindow> Windows(bool all = false)
    {
        var list = new List<VisibleWindow>();
        var name = new System.Text.StringBuilder(64);
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || IsIconic(window)) return true;
            if (DwmGetWindowAttribute(window, 14 /* DWMWA_CLOAKED */, out var cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            if (!all && (GetWindowLong(window, -20 /* GWL_EXSTYLE */) & 0x20 /* WS_EX_TRANSPARENT */) != 0) return true;
            GetClassName(window, name, name.Capacity);
            if (name.ToString() is "Progman" or "WorkerW") return true;
            var thread = GetWindowThreadProcessId(window, out var process);
            if (thread != 0 && Displays.VisibleBounds(window) is { IsEmpty: false } bounds)
            {
                var title = new System.Text.StringBuilder(256);
                GetWindowText(window, title, title.Capacity);
                list.Add(new VisibleWindow(window, thread, process, bounds, title.ToString()));
                // A Store app's window belongs to Windows' frame program; the app itself owns a child of it.
                if (all && name.ToString() == "ApplicationFrameWindow")
                    for (var child = FindWindowEx(window, 0, "Windows.UI.Core.CoreWindow", null); child != 0;
                         child = FindWindowEx(window, child, "Windows.UI.Core.CoreWindow", null))
                        if (GetWindowThreadProcessId(child, out var app) != 0) list.Add(new VisibleWindow(window, thread, app, bounds));
            }
            return true;
        }, 0);
        return list;
    }

    /// <summary>
    /// A part of a frozen picture with pixels of its own: a CroppedBitmap would keep the whole display in memory for as long as a
    /// small part of it is edited or pinned.
    /// </summary>
    internal static BitmapSource Own(BitmapSource shot, Int32Rect area)
    {
        var stride = (area.Width * shot.Format.BitsPerPixel + 7) / 8;
        var pixels = new byte[stride * area.Height];
        shot.CopyPixels(area, pixels, stride, 0);
        var own = BitmapSource.Create(area.Width, area.Height, shot.DpiX, shot.DpiY, shot.Format, shot.Palette, pixels, stride);
        own.Freeze();
        return own;
    }

    /// <summary>
    /// What the picture of a chosen window has that the person may not expect, as text keys. It is cut out of the screen: another
    /// program's window on top of it (<paramref name="above"/>) is in it, and what reaches past its display is not.
    /// </summary>
    internal static IReadOnlyList<string> WindowWarnings(Int32Rect window, Int32Rect display, IEnumerable<Int32Rect> above)
    {
        static Rect Of(Int32Rect r) => new(r.X, r.Y, r.Width, r.Height);
        var shown = Rect.Intersect(Of(window), Of(display));
        var warnings = new List<string>();
        if (above.Any(other => Rect.Intersect(Of(other), shown) is { Width: > 0, Height: > 0 })) warnings.Add("CaptureWindowCovered");
        if (shown != Of(window)) warnings.Add("CaptureWindowCut");
        return warnings;
    }

    /// <summary>
    /// The same for a window chosen on a picture that took a moment: <paramref name="seen"/> are the window lists read before the
    /// first display was copied and after each. What was above the window in any of them may be in the picture; a window that moved
    /// or went meanwhile is said too.
    /// </summary>
    internal static IReadOnlyList<string> WindowWarnings(VisibleWindow chosen, Int32Rect display, IReadOnlyList<IReadOnlyList<VisibleWindow>> seen, uint own)
    {
        var above = seen.SelectMany(list => list.TakeWhile(w => w.Handle != chosen.Handle).Where(w => w.Process != own).Select(w => w.Bounds));
        var warnings = WindowWarnings(chosen.Bounds, display, above);
        return seen.All(list => list.Any(w => w.Handle == chosen.Handle && w.Bounds == chosen.Bounds)) ? warnings : [.. warnings, "CaptureWindowChanged"];
    }

    /// <summary>
    /// The one answer of the picker's windows: a choice, or nothing as soon as one of them closes in any other way (Alt+F4). The first
    /// answer closes them all.
    /// </summary>
    internal sealed class Choice<T> where T : class
    {
        private readonly TaskCompletionSource<T?> _done = new();
        private readonly List<Window> _windows = [];
        private bool _answered;

        internal Task<T?> Made => _done.Task;

        internal void Add(Window window)
        {
            _windows.Add(window);
            window.Closed += (_, _) => Finish(null);
        }

        internal void Finish(T? result)
        {
            if (_answered) return;
            _answered = true; // before closing: the windows that close now answer nothing
            foreach (var window in _windows.ToArray()) window.Close();
            _done.TrySetResult(result);
        }
    }

    // ---- screen capture ----

    internal readonly record struct Monitor(int X, int Y, int Width, int Height)
    {
        internal Int32Rect Bounds => new(X, Y, Width, Height);
    }

    private static List<(Monitor Monitor, BitmapSource Shot)> FreezeMonitors(Action? afterEach = null)
    {
        var shots = new List<(Monitor, BitmapSource)>();
        foreach (var monitor in Monitors())
        {
            if (Capture(monitor) is { } shot) shots.Add((monitor, shot));
            afterEach?.Invoke();
        }
        return shots;
    }

    internal static BitmapSource? Grab(Int32Rect area) => Capture(new Monitor(area.X, area.Y, area.Width, area.Height));

    private static List<Monitor> Monitors()
    {
        var list = new List<Monitor>();
        EnumDisplayMonitors(0, 0, (handle, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(handle, ref info) && info.Monitor.Right > info.Monitor.Left && info.Monitor.Bottom > info.Monitor.Top)
                list.Add(new Monitor(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right - info.Monitor.Left, info.Monitor.Bottom - info.Monitor.Top));
            return true;
        }, 0);
        return list;
    }

    private static BitmapSource? Capture(Monitor monitor)
    {
        var screen = GetDC(0);
        if (screen == 0) return null;
        var memory = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, monitor.Width, monitor.Height);
        try
        {
            if (memory == 0 || bitmap == 0) return null;
            var old = SelectObject(memory, bitmap);
            var copied = BitBlt(memory, 0, 0, monitor.Width, monitor.Height, screen, monitor.X, monitor.Y, 0x00CC0020 | 0x40000000 /* SRCCOPY | CAPTUREBLT */);
            SelectObject(memory, old);
            if (!copied) return null;
            var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            if (bitmap != 0) DeleteObject(bitmap);
            if (memory != 0) DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }

    /// <summary>A full-monitor window over a frozen picture of that monitor, with the dimmed surround and the selection rectangle.</summary>
    internal sealed class RegionPicker : Window
    {
        /// <summary>Where Narrator hears the highlighted window.</summary>
        internal readonly TextBlock Heard = new();
        private readonly Monitor _monitor;
        private readonly BitmapSource _shot;
        private readonly Action<Picked?> _finish;
        private readonly Canvas _canvas = new();
        private readonly Path _dim = new() { Fill = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), IsHitTestVisible = false };
        private readonly Rectangle _frame = new() { Stroke = Brushes.White, StrokeThickness = 1.5, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        private Point? _start;
        private readonly IReadOnlyList<WindowSlice>? _windows;
        private readonly Int32Rect[]? _areas;
        private int _chosen = -1;

        public RegionPicker(Monitor monitor, BitmapSource shot, string hint, Action<Picked?> finish,
            IReadOnlyList<WindowSlice>? windows, Action<RegionPicker, int> onwards)
        {
            _monitor = monitor;
            _shot = shot;
            _finish = finish;
            _windows = windows;
            _areas = windows?.Select(w => w.Area).ToArray();
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Cursor = windows is null ? Cursors.Cross : Cursors.Hand;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Background = Brushes.Black;
            System.Windows.Automation.AutomationProperties.SetName(this, hint);
            var grid = new Grid();
            grid.Children.Add(new Image { Source = shot, Stretch = Stretch.Fill, IsHitTestVisible = false });
            grid.Children.Add(_dim);
            grid.Children.Add(_canvas);
            _canvas.Children.Add(_frame);
            var banner = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x18, 0x1A, 0x1E)), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 8, 14, 8),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 28, 0, 0), IsHitTestVisible = false,
                Child = new TextBlock { Text = hint, Foreground = Brushes.White, FontSize = 14 }
            };
            grid.Children.Add(banner);
            // Not seen: it only says to Narrator which window the highlight is on.
            Heard.Opacity = 0;
            Heard.IsHitTestVisible = false;
            grid.Children.Add(Heard);
            Content = grid;
            SourceInitialized += (_, _) =>
            {
                // Exactly this monitor, in real pixels, whatever its scaling.
                SetWindowPos(new WindowInteropHelper(this).Handle, new nint(-1), monitor.X, monitor.Y, monitor.Width, monitor.Height, 0x0010 /* no activate */);
                RedrawDim(null);
            };
            SizeChanged += (_, _) => RedrawDim(CurrentRect());
            MouseLeftButtonDown += (_, e) => { if (_windows is null) { _start = e.GetPosition(grid); CaptureMouse(); _frame.Visibility = Visibility.Visible; Update(e.GetPosition(grid)); } };
            (int X, int Y) PixelAt(Point at) => ((int)Math.Floor(at.X * _shot.PixelWidth / Math.Max(1, grid.ActualWidth)),
                (int)Math.Floor(at.Y * _shot.PixelHeight / Math.Max(1, grid.ActualHeight)));
            MouseMove += (_, e) =>
            {
                if (_areas is not null)
                {
                    var at = PixelAt(e.GetPosition(grid));
                    Choose(WindowAt(_areas, at.X, at.Y));
                }
                else if (_start is not null) Update(e.GetPosition(grid));
            };
            MouseLeftButtonUp += (_, e) =>
            {
                if (_areas is not null)
                {
                    var at = PixelAt(e.GetPosition(grid));
                    Choose(WindowAt(_areas, at.X, at.Y));
                    if (_chosen >= 0) FinishWindow(at.X, at.Y);
                    return;
                }
                if (_start is not { } from) return;
                ReleaseMouseCapture();
                var rect = Selection(from, e.GetPosition(grid), _shot.PixelWidth / grid.ActualWidth, _shot.PixelHeight / grid.ActualHeight, _shot.PixelWidth, _shot.PixelHeight);
                _start = null;
                if (rect is { } area) _finish(new Picked(_shot, area, Place: new Int32Rect(_monitor.X + area.X, _monitor.Y + area.Y, area.Width, area.Height)));
                else { _frame.Visibility = Visibility.Collapsed; RedrawDim(null); }   // a click: nothing chosen, keep going
            };
            MouseRightButtonUp += (_, _) => _finish(null);
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { e.Handled = true; _finish(null); }
                if (_windows is null) return;
                if (e.Key == Key.Enter && _chosen >= 0)
                {
                    e.Handled = true;
                    var area = _windows[_chosen].Area;
                    FinishWindow(area.X + area.Width / 2, area.Y + area.Height / 2);
                }
                if (e.Key is Key.Tab or Key.Left or Key.Right or Key.Up or Key.Down)
                {
                    e.Handled = true;
                    var step = e.Key is Key.Left or Key.Up || e.Key == Key.Tab && (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1;
                    var next = _chosen < 0 && step < 0 ? _windows.Count - 1 : _chosen + step;
                    if (next >= 0 && next < _windows.Count) Choose(next);
                    else onwards(this, step);
                }
            };
            // A full-screen picker must never stay: right-click or Esc cancel, and after 90 seconds it cancels itself (for example when the keyboard went elsewhere).
            var timeout = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(90) };
            timeout.Tick += (_, _) => { timeout.Stop(); _finish(null); };
            timeout.Start();
            Closed += (_, _) => { timeout.Stop(); _canvas.Children.Clear(); };
        }

        internal bool Contains(int x, int y) => x >= _monitor.X && y >= _monitor.Y && x < _monitor.X + _monitor.Width && y < _monitor.Y + _monitor.Height;

        /// <summary>Takes the keyboard on the first or last window here; false when this monitor has none.</summary>
        internal bool Enter(int step)
        {
            if (_windows is not { Count: > 0 }) return false;
            Activate();
            Choose(step < 0 ? _windows.Count - 1 : 0);
            return true;
        }

        private void FinishWindow(int x, int y)
        {
            var (window, area) = _windows![_chosen];
            var viewport = new Int32Rect(_monitor.X + area.X, _monitor.Y + area.Y, area.Width, area.Height);
            var target = new WindowTarget(window.Handle, window.Thread, window.Process, window.Bounds, _monitor.Bounds,
                viewport, _monitor.X + x, _monitor.Y + y);
            _finish(new Picked(_shot, area, target));
        }

        internal void Choose(int window)
        {
            // The mouse asks on every move: the title is said when the highlight goes to another window.
            if (window != _chosen)
            {
                Heard.Text = ""; // the same title twice is still another window
                if (window >= 0) ScreenReader.Announce(Heard, _windows![window].Window.Title, polite: true);
            }
            _chosen = window;
            if (window < 0)
            {
                _frame.Visibility = Visibility.Collapsed;
                RedrawDim(null);
                return;
            }
            double x = ActualWidth / _shot.PixelWidth, y = ActualHeight / _shot.PixelHeight;
            var area = _windows![window].Area;
            var rect = new Rect(area.X * x, area.Y * y, area.Width * x, area.Height * y);
            Canvas.SetLeft(_frame, rect.Left);
            Canvas.SetTop(_frame, rect.Top);
            _frame.Width = rect.Width;
            _frame.Height = rect.Height;
            _frame.Visibility = Visibility.Visible;
            RedrawDim(rect);
        }

        private Rect? CurrentRect() => _frame.Visibility == Visibility.Visible ? new Rect(Canvas.GetLeft(_frame), Canvas.GetTop(_frame), _frame.Width, _frame.Height) : null;

        private void Update(Point to)
        {
            if (_start is not { } from) return;
            var rect = new Rect(from, to);
            Canvas.SetLeft(_frame, rect.Left);
            Canvas.SetTop(_frame, rect.Top);
            _frame.Width = rect.Width;
            _frame.Height = rect.Height;
            RedrawDim(rect);
        }

        private void RedrawDim(Rect? hole)
        {
            var full = new RectangleGeometry(new Rect(0, 0, Math.Max(1, ActualWidth), Math.Max(1, ActualHeight)));
            _dim.Data = hole is { } rect && rect.Width > 0 && rect.Height > 0 ? new CombinedGeometry(GeometryCombineMode.Exclude, full, new RectangleGeometry(rect)) : full;
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public int Flags; }
    private delegate bool MonitorCallback(nint monitor, nint dc, nint rect, nint data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint data);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint target, int x, int y, int width, int height, nint source, int sourceX, int sourceY, uint operation);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    private delegate bool WindowCallback(nint window, nint data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string? className, string? title);
    [DllImport("user32.dll")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, System.Text.StringBuilder text, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, System.Text.StringBuilder name, int count);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
}
