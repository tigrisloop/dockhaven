using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Dockhaven.Widgets;

namespace Dockhaven.Services;

/// <summary>
/// Copy text from anywhere on the screen: the screen is frozen as a picture, the user drags over the words, and Windows' own text
/// recognition (the same engine the clipboard "OCR" button uses) reads that part. Only the text goes to the clipboard: the
/// picture stays in memory for the few seconds the selection takes and is never saved, logged or sent anywhere.
/// </summary>
internal static class ScreenTextGrab
{
    private static bool _active;
    private static List<RegionPicker> _pickers = [];
    private static Int32Rect _area; // the last chosen rectangle, in screen pixels
    private static string _hint = "ScreenTextHint";

    /// <summary>Starts a selection and copies its text. <paramref name="delayMs"/> lets a window that is closing (Quick Search, Start) fade out first.</summary>
    internal static async void Start(int delayMs = 0)
    {
        var (text, error) = await ReadRegionAsync(delayMs);
        if (text is not null && !SetClipboard(text)) error = "ScreenTextFailed";
        if (error is not null) Ui.ShowHud("IconClipboard", UiText.Get(error));
        else if (text is not null) Ui.ShowHud("IconCheck", UiText.Get("ScreenTextCopied"));
    }

    /// <summary>
    /// Lets the person drag over a part of the screen and reads its text; the clipboard is not touched. Both values are null when
    /// nothing was chosen or a selection is already open; an error is a UiText key.
    /// </summary>
    internal static async Task<(string? Text, string? ErrorKey)> ReadRegionAsync(int delayMs = 0)
    {
        if (_active) return (null, null);
        _active = true;
        try
        {
            if (delayMs > 0) await Task.Delay(delayMs);
            return await Pick() is { } image ? await Read(image) : (null, null);
        }
        catch (Exception ex) when (ex is COMException or ExternalException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            AppLog.Write($"Screen text: {ex.GetType().Name}: {ex.Message}");
            return (null, "ScreenTextFailed");
        }
        finally { _active = false; }
    }

    // ---- choosing the part of the screen ----

    /// <summary>The same picker, asked only for the place: the chosen rectangle in screen pixels, or null when nothing was chosen.</summary>
    internal static async Task<Int32Rect?> PickAreaAsync(string hintKey, int delayMs = 0)
    {
        if (_active) return null;
        _active = true;
        try
        {
            if (delayMs > 0) await Task.Delay(delayMs);
            _hint = hintKey;
            return await Pick() is null ? null : _area;
        }
        catch (Exception ex) when (ex is COMException or ExternalException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            AppLog.Write($"Screen area: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
        finally { _hint = "ScreenTextHint"; _active = false; }
    }

    private static Task<BitmapSource?> Pick()
    {
        var done = new TaskCompletionSource<BitmapSource?>();
        _pickers = [];
        void Finish((BitmapSource Shot, Int32Rect Area)? result)
        {
            if (done.Task.IsCompleted) return;
            BitmapSource? crop = null;
            if (result is { } chosen)
            {
                var cropped = new CroppedBitmap(chosen.Shot, chosen.Area);
                cropped.Freeze();
                crop = cropped;
            }
            foreach (var picker in _pickers.ToArray()) picker.Close();
            _pickers = [];
            done.TrySetResult(crop);
        }
        foreach (var monitor in Monitors())
            if (Capture(monitor) is { } shot) _pickers.Add(new RegionPicker(monitor, shot, Finish));
        if (_pickers.Count == 0) return Task.FromResult<BitmapSource?>(null);
        foreach (var picker in _pickers) picker.Show();
        // The picker on the monitor under the pointer takes the keyboard (Esc); the others still take the mouse.
        GetCursorPos(out var at);
        (_pickers.FirstOrDefault(p => p.Contains(at.X, at.Y)) ?? _pickers[0]).Activate();
        return done.Task;
    }

    // ---- reading it ----

    private static async Task<(string? Text, string? ErrorKey)> Read(BitmapSource image)
    {
        var languages = Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages;
        var tag = PickLanguage(languages.Select(l => l.LanguageTag).ToArray(), UiText.ContentLanguage.IetfLanguageTag,
            Windows.System.UserProfile.GlobalizationPreferences.Languages.ToArray());
        if (tag is null) return (null, "ScreenTextNoLanguage");
        var language = languages.First(l => l.LanguageTag == tag);
        // Small selections read better when enlarged.
        if (Math.Min(image.PixelWidth, image.PixelHeight) < 100)
        {
            var scale = Math.Min(3.0, 100.0 / Math.Min(image.PixelWidth, image.PixelHeight));
            var bigger = new TransformedBitmap(image, new ScaleTransform(scale, scale));
            bigger.Freeze();
            image = bigger;
        }
        var text = (await ClipboardOcr.Read(image, language)).Trim();
        return text.Length == 0 ? (null, "ScreenTextNone") : (text, null);
    }

    /// <summary>The recognizer to use: the interface language if Windows has it, else the first of the user's languages that has one, else any.</summary>
    internal static string? PickLanguage(IReadOnlyList<string> available, string interfaceTag, IReadOnlyList<string> userLanguages)
    {
        if (available.Count == 0) return null;
        static string Base(string tag) => tag.Split('-')[0];
        string? Match(string wanted) =>
            available.FirstOrDefault(a => string.Equals(a, wanted, StringComparison.OrdinalIgnoreCase))
            ?? available.FirstOrDefault(a => string.Equals(Base(a), Base(wanted), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(interfaceTag) && Match(interfaceTag) is { } own) return own;
        foreach (var language in userLanguages)
            if (Match(language) is { } found) return found;
        return available[0];
    }

    private static bool SetClipboard(string text)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try { Clipboard.SetText(text); return true; }
            catch (COMException) { System.Threading.Thread.Sleep(60); }
        }
        return false;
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

    // ---- screen capture ----

    private readonly record struct Monitor(int X, int Y, int Width, int Height);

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
    private sealed class RegionPicker : Window
    {
        private readonly Monitor _monitor;
        private readonly BitmapSource _shot;
        private readonly Action<(BitmapSource, Int32Rect)?> _finish;
        private readonly Canvas _canvas = new();
        private readonly Path _dim = new() { Fill = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), IsHitTestVisible = false };
        private readonly Rectangle _frame = new() { Stroke = Brushes.White, StrokeThickness = 1.5, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        private Point? _start;

        public RegionPicker(Monitor monitor, BitmapSource shot, Action<(BitmapSource, Int32Rect)?> finish)
        {
            _monitor = monitor;
            _shot = shot;
            _finish = finish;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Cursor = Cursors.Cross;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Background = Brushes.Black;
            System.Windows.Automation.AutomationProperties.SetName(this, UiText.Get(_hint));
            var grid = new Grid();
            grid.Children.Add(new Image { Source = shot, Stretch = Stretch.Fill, IsHitTestVisible = false });
            grid.Children.Add(_dim);
            grid.Children.Add(_canvas);
            _canvas.Children.Add(_frame);
            var hint = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x18, 0x1A, 0x1E)), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 8, 14, 8),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 28, 0, 0), IsHitTestVisible = false,
                Child = new TextBlock { Text = UiText.Get(_hint), Foreground = Brushes.White, FontSize = 14 }
            };
            grid.Children.Add(hint);
            Content = grid;
            SourceInitialized += (_, _) =>
            {
                // Exactly this monitor, in real pixels, whatever its scaling.
                SetWindowPos(new WindowInteropHelper(this).Handle, new nint(-1), monitor.X, monitor.Y, monitor.Width, monitor.Height, 0x0010 /* no activate */);
                RedrawDim(null);
            };
            SizeChanged += (_, _) => RedrawDim(CurrentRect());
            MouseLeftButtonDown += (_, e) => { _start = e.GetPosition(grid); CaptureMouse(); _frame.Visibility = Visibility.Visible; Update(e.GetPosition(grid)); };
            MouseMove += (_, e) => { if (_start is not null) Update(e.GetPosition(grid)); };
            MouseLeftButtonUp += (_, e) =>
            {
                if (_start is not { } from) return;
                ReleaseMouseCapture();
                var rect = ScreenTextGrab.Selection(from, e.GetPosition(grid), _shot.PixelWidth / grid.ActualWidth, _shot.PixelHeight / grid.ActualHeight, _shot.PixelWidth, _shot.PixelHeight);
                _start = null;
                if (rect is { } area)
                {
                    _area = new Int32Rect(_monitor.X + area.X, _monitor.Y + area.Y, area.Width, area.Height);
                    _finish((_shot, area));
                }
                else { _frame.Visibility = Visibility.Collapsed; RedrawDim(null); }   // a click: nothing chosen, keep going
            };
            MouseRightButtonUp += (_, _) => _finish(null);
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; _finish(null); } };
            // A full-screen picker must never stay: right-click or Esc cancel, and after 90 seconds it cancels itself (for example when the keyboard went elsewhere).
            var timeout = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(90) };
            timeout.Tick += (_, _) => { timeout.Stop(); _finish(null); };
            timeout.Start();
            Closed += (_, _) => { timeout.Stop(); _canvas.Children.Clear(); };
        }

        internal bool Contains(int x, int y) => x >= _monitor.X && y >= _monitor.Y && x < _monitor.X + _monitor.Width && y < _monitor.Y + _monitor.Height;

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
}
