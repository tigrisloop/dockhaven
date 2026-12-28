using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace Dockhaven.Services;

/// <summary>
/// Frosted glass made from what is on the screen right now: the pixels under a surface are copied once, made small
/// and blurred, and darkened by a veil. The picture is about a sixth of the size (it is soft anyway), so a whole
/// panel's glass costs a few hundred kilobytes and is drawn once, when the surface opens.
/// </summary>
internal static class ScreenGlass
{
    private const int Shrink = 6;

    /// <summary>
    /// The blurred, veiled picture of <paramref name="area"/> (screen pixels), or null when the screen could not be
    /// read. Call it before the surface itself is on the screen, or the picture shows the surface.
    /// </summary>
    public static BitmapSource? Capture(Int32Rect area, Color veil, double blur = 9)
    {
        if (area.Width < Shrink || area.Height < Shrink) return null;
        var sharp = Copy(area);
        return sharp is null ? null : Capture(sharp, veil, blur);
    }

    /// <summary>The same picture made from a copy of the screen already taken.</summary>
    public static BitmapSource? Capture(BitmapSource sharp, Color veil, double blur = 9)
    {
        if (sharp.PixelWidth < Shrink || sharp.PixelHeight < Shrink) return null;
        try
        {
            var small = new CachedBitmap(new TransformedBitmap(sharp, new ScaleTransform(1.0 / Shrink, 1.0 / Shrink)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            int width = small.PixelWidth, height = small.PixelHeight;
            var picture = new DrawingVisual { Effect = new BlurEffect { Radius = blur, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Quality } };
            using (var dc = picture.RenderOpen())
            {
                // Drawn a little larger, so the blur does not pull the dark outside into the edges.
                dc.DrawImage(small, new Rect(-blur, -blur, width + 2 * blur, height + 2 * blur));
            }
            var tint = new DrawingVisual();
            using (var dc = tint.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(veil), null, new Rect(0, 0, width, height));
            var both = new ContainerVisual();
            both.Children.Add(picture);
            both.Children.Add(tint);
            var result = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            result.Render(both);
            result.Freeze();
            return result;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or COMException or OutOfMemoryException)
        {
            return null;
        }
    }

    private const uint SourceCopy = 0x00CC0020;

    private static BitmapSource? Copy(Int32Rect area)
    {
        if (area.Width <= 0 || area.Height <= 0) return null;
        var screen = GetDC(0);
        if (screen == 0) return null;
        try
        {
            using var canvas = new Canvas(screen, area.Width, area.Height);
            return canvas.Bits != 0 && BitBlt(canvas.Dc, 0, 0, area.Width, area.Height, screen, area.X, area.Y, SourceCopy) ? canvas.Picture() : null;
        }
        finally
        {
            ReleaseDC(0, screen);
        }
    }

    /// <summary>
    /// A window below a surface, with its place on the screen (all of it, and the part that is really drawn: Windows
    /// keeps an unseen frame around most windows).
    /// </summary>
    internal readonly record struct Layer(nint Window, Int32Rect Place, Int32Rect Visible, bool Desktop);

    /// <summary>
    /// What stands behind <paramref name="surface"/> in <paramref name="area"/>, from the top down, the desktop last. Cheap (no picture is
    /// taken), so it can be asked often. Dockhaven's own windows and see-through overlays (a layered or click-through window) are not counted.
    /// Empty when the bottom is not found (Explorer hangs or starts again): a picture without it would be black there.
    /// </summary>
    internal static List<Layer> Behind(nint surface, Int32Rect area)
    {
        var layers = new List<Layer>();
        var window = GetWindow(surface, 2 /* GW_HWNDNEXT */);
        for (var i = 0; window != 0 && i < 4000; i++, window = GetWindow(window, 2))
        {
            // A window a per-app rule made see-through is still a window behind the dock, not an overlay.
            if (!IsWindowVisible(window) || IsIconic(window)
                || (GetWindowLong(window, -20) & 0x00080000 /* WS_EX_LAYERED */) != 0 && WindowOpacity.AlphaOf(window) is null) continue;
            var place = Displays.Bounds(window);
            if (!Meet(place, area)) continue;
            GetWindowThreadProcessId(window, out var process);
            if (process == (uint)Environment.ProcessId || DwmGetWindowAttribute(window, 14 /* DWMWA_CLOAKED */, out var cloaked, 4) == 0 && cloaked != 0) continue;
            var name = new char[16];
            var kind = new string(name, 0, GetClassName(window, name, name.Length));
            // The desktop. Older Windows splits it in two: the window with the icons, which has no picture, above the one with the wallpaper.
            var desktop = kind == "Progman" || kind == "WorkerW" && FindWindowEx(window, 0, "SHELLDLL_DefView", null) == 0;
            if (kind == "WorkerW" && !desktop) continue;
            if (!desktop && (GetWindowLong(window, -20) & 0x20 /* WS_EX_TRANSPARENT: clicks go through */) != 0) continue;
            var visible = desktop ? place : Displays.VisibleBounds(window);
            // A maximized window claims a frame's width more than its screen's work area, so it seems to reach under the dock; that part is never shown.
            if (WindowPlacement.IsZoomed(window) && Displays.TryGetAreas(Displays.MonitorFromWindow(window, 2), out _, out var work)) visible = Common(visible, work);
            if (!Meet(visible, area) || IsHungAppWindow(window)) continue;
            layers.Add(new(window, place, visible, desktop));
            if (desktop) return layers;
            if (visible.X <= area.X && visible.Y <= area.Y && visible.X + visible.Width >= area.X + area.Width && visible.Y + visible.Height >= area.Y + area.Height) return layers; // nothing below it shows
        }
        return [];
    }

    /// <summary>The part two areas share; empty when they share none.</summary>
    internal static Int32Rect Common(Int32Rect a, Int32Rect b)
    {
        int left = Math.Max(a.X, b.X), top = Math.Max(a.Y, b.Y);
        int right = Math.Min(a.X + a.Width, b.X + b.Width), bottom = Math.Min(a.Y + a.Height, b.Y + b.Height);
        return right > left && bottom > top ? new(left, top, right - left, bottom - top) : Int32Rect.Empty;
    }

    internal static bool Meet(Int32Rect a, Int32Rect b) =>
        a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    /// <summary>
    /// The picture of <paramref name="area"/> made of <paramref name="layers"/> alone, so the surface above them is not in it (a copy of
    /// the screen shows the surface too, and glass made from that shows itself). Each window hands over its whole picture, which takes
    /// tens of milliseconds: call it off the UI thread. <paramref name="stamp"/> tells two pictures apart; no picture is made when it is
    /// still <paramref name="known"/>. Null with stamp 0 when Windows gave nothing.
    /// </summary>
    internal static (BitmapSource? Picture, int Stamp) Copy(IReadOnlyList<Layer> layers, Int32Rect area, int known)
    {
        if (layers.Count == 0 || area.Width <= 0 || area.Height <= 0) return (null, 0);
        var screen = GetDC(0);
        if (screen == 0) return (null, 0);
        try
        {
            using var canvas = new Canvas(screen, area.Width, area.Height);
            if (canvas.Bits == 0) return (null, 0);
            for (var i = layers.Count - 1; i >= 0; i--)
            {
                var (window, place, visible, _) = layers[i];
                using var whole = new Canvas(screen, place.Width, place.Height);
                if (whole.Bits == 0 || !PrintWindow(window, whole.Dc, 2 /* PW_RENDERFULLCONTENT */)) return (null, 0);
                var part = Common(visible, area);
                if (!BitBlt(canvas.Dc, part.X - area.X, part.Y - area.Y, part.Width, part.Height, whole.Dc, part.X - place.X, part.Y - place.Y, SourceCopy)) return (null, 0);
            }
            var stamp = canvas.Stamp();
            return (stamp == known ? null : canvas.Picture(), stamp);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or COMException or OutOfMemoryException)
        {
            return (null, 0); // no memory for a picture: the wallpaper glass stands in, the dock goes on
        }
        finally
        {
            ReleaseDC(0, screen);
        }
    }

    /// <summary>A picture in memory that Windows can draw into.</summary>
    private sealed class Canvas : IDisposable
    {
        private readonly nint _bitmap, _previous;
        private readonly int _width, _height;
        public nint Dc { get; }
        public nint Bits { get; }

        public Canvas(nint screen, int width, int height)
        {
            (_width, _height) = (width, height);
            Dc = CreateCompatibleDC(screen);
            var header = new BitmapInfoHeader { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
            _bitmap = CreateDIBSection(screen, ref header, 0, out var bits, 0, 0);
            if (_bitmap == 0) return;
            _previous = SelectObject(Dc, _bitmap);
            Bits = bits;
        }

        /// <summary>Never 0; the same for two equal pictures.</summary>
        public int Stamp()
        {
            GdiFlush();
            return RtlComputeCrc32(0, Bits, _width * _height * 4) is var stamp and not 0 ? stamp : 1;
        }

        public BitmapSource Picture()
        {
            GdiFlush();
            var image = BitmapSource.Create(_width, _height, 96, 96, PixelFormats.Bgr32, null, Bits, _width * _height * 4, _width * 4);
            image.Freeze();
            return image;
        }

        public void Dispose()
        {
            if (_previous != 0) SelectObject(Dc, _previous);
            if (_bitmap != 0) DeleteObject(_bitmap);
            DeleteDC(Dc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
    }

    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint next);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsHungAppWindow(nint window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, [Out] char[] name, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string kind, string? title);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PrintWindow(nint window, nint dc, uint flags);
    [DllImport("ntdll.dll")] private static extern int RtlComputeCrc32(int start, nint bytes, int size);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BitmapInfoHeader header, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint target, int x, int y, int width, int height, nint source, int sx, int sy, uint op);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
}
