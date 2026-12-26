using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Dockhaven.Services;

/// <summary>
/// The pictures of the windows: small windows of Dockhaven that show a DWM thumbnail, never take the focus and are drawn at
/// exact screen pixels. They move for the slide; a strip stays over what is left in sight and takes the click, so that it does
/// not reach the program underneath (a window slid to the left leaves its close button there).
/// </summary>
internal sealed class RevealPictures(Dispatcher dispatcher) : IRevealPictures
{
    private const double SlideMilliseconds = 230;
    private readonly List<(Picture Picture, Int32Rect From, Int32Rect To)> _sliding = [];
    private readonly List<Picture> _strips = [];
    private readonly Stopwatch _watch = new();
    private Action? _covered, _arrived;

    public void Slide(IReadOnlyList<RevealSlide> slides, bool animate, Action covered, Action arrived)
    {
        Clear();
        (_covered, _arrived) = (covered, arrived);
        if (animate)
        {
            // The bottom one first, so that each later one lies on the one before.
            foreach (var slide in slides.Reverse())
                if (Picture.Show(slide.Window, slide.From, onTop: true) is { } picture) _sliding.Add((picture, slide.From, slide.To));
        }

        if (_sliding.Count == 0)
        {
            Finish();
            return;
        }

        DwmFlush(); // the pictures are on the screen before the windows move behind them
        _covered = null;
        covered();
        // A window that was maximized has another invisible border now.
        foreach (var (picture, from, _) in _sliding)
        {
            var frame = Displays.VisibleBounds(picture.Source);
            picture.Aim(new Int32Rect(frame.X, frame.Y, from.Width, from.Height));
        }
        _watch.Restart();
        CompositionTarget.Rendering += Frame;
    }

    private void Frame(object? sender, EventArgs e)
    {
        var t = Math.Min(1, _watch.Elapsed.TotalMilliseconds / SlideMilliseconds);
        var eased = 1 - Math.Pow(1 - t, 3);
        foreach (var (picture, from, to) in _sliding)
            picture.MoveTo(new((int)Math.Round(from.X + (to.X - from.X) * eased), (int)Math.Round(from.Y + (to.Y - from.Y) * eased),
                from.Width, from.Height));
        if (t >= 1) Finish();
    }

    public void Finish()
    {
        if (_arrived is not { } arrived) return;
        var covered = _covered;
        (_covered, _arrived) = (null, null);
        CompositionTarget.Rendering -= Frame;
        var sliding = _sliding.ToArray();
        _sliding.Clear();
        try
        {
            covered?.Invoke();
            arrived();
        }
        finally
        {
            if (sliding.Length > 0) DwmFlush(); // what comes under them is on the screen before they go
            foreach (var (picture, _, _) in sliding) picture.Close();
        }
    }

    public void Strips(IReadOnlyList<RevealSlide> slides, Action<nint> clicked)
    {
        foreach (var slide in slides)
        {
            if (Picture.Show(slide.Window, slide.To, onTop: false) is not { } strip) continue;
            var window = slide.Window;
            // Posted: the click closes the strip it came from.
            strip.Clicked = () => dispatcher.BeginInvoke(() => clicked(window));
            _strips.Add(strip);
        }
    }

    public void Drop(nint window)
    {
        foreach (var strip in _strips.Where(strip => strip.Source == window).ToArray())
        {
            strip.Close();
            _strips.Remove(strip);
        }
    }

    public void Clear()
    {
        CompositionTarget.Rendering -= Frame;
        (_covered, _arrived) = (null, null);
        foreach (var (picture, _, _) in _sliding) picture.Close();
        foreach (var strip in _strips) strip.Close();
        _sliding.Clear();
        _strips.Clear();
    }

    private sealed class Picture
    {
        private HwndSource _window = null!;
        private nint _thumbnail;

        internal nint Source { get; private init; }
        internal Action Clicked { get; set; } = static () => { };

        /// <summary>
        /// A picture of the part of <paramref name="source"/> that is at <paramref name="place"/> on the screen now, shown there.
        /// Null when Windows gives no picture of that window; it then moves without one.
        /// </summary>
        internal static Picture? Show(nint source, Int32Rect place, bool onTop)
        {
            var bounds = Displays.Bounds(source);
            if (bounds.IsEmpty || place.Width <= 0 || place.Height <= 0) return null;
            var picture = new Picture { Source = source };
            // The strip of an always-on-top window has to be one itself, or it lies under the window it is to cover.
            var covers = !onTop && (GetWindowLong(source, -20) & 0x8 /* WS_EX_TOPMOST */) != 0;
            var parameters = new HwndSourceParameters("Dockhaven")
            {
                WindowStyle = unchecked((int)0x80000000) /* WS_POPUP */,
                ExtendedWindowStyle = 0x80 | 0x08000000 | (onTop || covers ? 0x8 : 0) /* tool window, never activated, on top */,
                PositionX = place.X, PositionY = place.Y, Width = place.Width, Height = place.Height
            };
            picture._window = new HwndSource(parameters);
            picture._window.AddHook(picture.Messages);
            if (DwmRegisterThumbnail(picture._window.Handle, source, out picture._thumbnail) != 0)
            {
                picture.Close();
                return null;
            }

            picture.Aim(place, bounds);
            picture.MoveTo(place);
            // Right above its window: below the dock, the taskbar and whatever else lies over that window. After an
            // always-on-top window a normal one's picture would become one itself. The window above can close or change places
            // before the picture gets there, so the place is looked at again.
            var handle = picture._window.Handle;
            for (var tries = 0; tries < 5; tries++)
            {
                var above = onTop ? -1 /* HWND_TOPMOST */ : GetWindow(source, 3 /* GW_HWNDPREV */);
                if (above == handle) break;
                if (!onTop && !covers && above != 0 && (GetWindowLong(above, -20) & 0x8 /* WS_EX_TOPMOST */) != 0) above = 0;
                if (covers && above == 0) above = -1;
                SetWindowPos(handle, above, 0, 0, 0, 0, 0x0013 /* no move, size or activation */);
                if (onTop) break;
            }
            SetWindowPos(handle, 0, 0, 0, 0, 0, 0x0057 /* show where it is; no move, size, order or activation */);
            return picture;
        }

        /// <summary>Shows the part of the window that is at <paramref name="place"/> while the window is at <paramref name="bounds"/>.</summary>
        private void Aim(Int32Rect place, Int32Rect bounds)
        {
            var (x, y) = (place.X - bounds.X, place.Y - bounds.Y);
            var properties = new Thumbnail
            {
                Flags = 0x1 | 0x2 | 0x4 | 0x8 /* destination, source, opacity, visible */,
                Destination = new() { Right = place.Width, Bottom = place.Height },
                From = new() { Left = x, Top = y, Right = x + place.Width, Bottom = y + place.Height },
                Opacity = 255,
                Visible = true
            };
            DwmUpdateThumbnailProperties(_thumbnail, ref properties);
        }

        /// <summary>The window has moved: shows what was its visible frame again.</summary>
        internal void Aim(Int32Rect frame) => Aim(frame, Displays.Bounds(Source));

        internal void MoveTo(Int32Rect place) =>
            SetWindowPos(_window.Handle, 0, place.X, place.Y, place.Width, place.Height, 0x0014 /* no z-order, no activation */);

        private nint Messages(nint window, int message, nint w, nint l, ref bool handled)
        {
            if (message == 0x0021 /* WM_MOUSEACTIVATE */)
            {
                handled = true;
                return 3; // MA_NOACTIVATE
            }
            if (message == 0x0202 /* WM_LBUTTONUP */) Clicked();
            return 0;
        }

        internal void Close()
        {
            if (_thumbnail != 0) DwmUnregisterThumbnail(_thumbnail);
            _thumbnail = 0;
            _window.Dispose();
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Thumbnail
    {
        public uint Flags;
        public Box Destination;
        public Box From;
        public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible;
        [MarshalAs(UnmanagedType.Bool)] public bool ClientAreaOnly;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(nint destination, nint source, out nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(nint thumbnail, ref Thumbnail properties);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
