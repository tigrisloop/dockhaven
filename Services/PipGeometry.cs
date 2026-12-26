using System.Windows;

namespace Dockhaven.Services;

internal enum PipCorner { BottomRight, TopRight, TopLeft, BottomLeft }

/// <summary>Where a picture-in-picture window stands and what it shows. Screen pixels, one scale per display (1 is 100 %).</summary>
internal static class PipGeometry
{
    private const double LongSide = 360, TallSide = 270, NarrowSide = 160, LowSide = 90, Margin = 16;
    private const int SmallestArea = 16;

    /// <summary>The window's size for a picture of this shape: inside 360 by 270, at least 160 by 90, never over half the work area.</summary>
    internal static (int Width, int Height) Size(double pictureWidth, double pictureHeight, Int32Rect work, double scale)
    {
        int most(double side, int available) => Math.Max(1, (int)Math.Round(Math.Min(side * scale, available / 2.0)));
        var (maxWidth, maxHeight) = (most(LongSide, work.Width), most(TallSide, work.Height));
        var fit = Fit(pictureWidth, pictureHeight, maxWidth, maxHeight);
        return (Math.Clamp(fit.Width, Math.Min(most(NarrowSide, work.Width), maxWidth), maxWidth),
            Math.Clamp(fit.Height, Math.Min(most(LowSide, work.Height), maxHeight), maxHeight));
    }

    /// <summary>The largest rectangle of the picture's shape inside the window, in the middle of it.</summary>
    internal static Int32Rect Fit(double pictureWidth, double pictureHeight, int width, int height)
    {
        var ratio = Math.Min(width / Math.Max(1, pictureWidth), height / Math.Max(1, pictureHeight));
        var w = Math.Clamp((int)Math.Round(pictureWidth * ratio), 1, Math.Max(1, width));
        var h = Math.Clamp((int)Math.Round(pictureHeight * ratio), 1, Math.Max(1, height));
        return new((width - w) / 2, (height - h) / 2, w, h);
    }

    internal static Int32Rect Place(Int32Rect work, PipCorner corner, int width, int height, double scale)
    {
        var margin = (int)Math.Round(Margin * scale);
        var x = corner is PipCorner.TopLeft or PipCorner.BottomLeft ? work.X + margin : work.X + work.Width - margin - width;
        var y = corner is PipCorner.TopLeft or PipCorner.TopRight ? work.Y + margin : work.Y + work.Height - margin - height;
        return new(x, y, width, height);
    }

    /// <summary>A new size for a window that stands somewhere: the edges nearer to the display's border stay where they are.</summary>
    internal static Int32Rect Resize(Int32Rect current, Int32Rect work, int width, int height)
    {
        var right = current.X + current.Width / 2 > work.X + work.Width / 2;
        var bottom = current.Y + current.Height / 2 > work.Y + work.Height / 2;
        return new(right ? current.X + current.Width - width : current.X, bottom ? current.Y + current.Height - height : current.Y, width, height);
    }

    /// <summary>
    /// Where the window goes after its display or work area changed: back into its corner. One the person has dragged stays where it
    /// is, brought inside the work area.
    /// </summary>
    internal static Int32Rect After(Int32Rect current, Int32Rect work, PipCorner corner, int width, int height, double scale, bool dragged) =>
        dragged ? new(Math.Clamp(current.X, work.X, work.X + work.Width - width), Math.Clamp(current.Y, work.Y, work.Y + work.Height - height), width, height)
            : Place(work, corner, width, height, scale);

    /// <summary>
    /// The chosen screen area as shares of the window's rectangle, cut to what is visible of the window; null when less than
    /// 16 pixels either way are left. Shares stay right when the window moves, and for a program that Windows stretches.
    /// </summary>
    internal static Rect? Share(Int32Rect chosen, Int32Rect bounds, Int32Rect visible)
    {
        if (bounds.IsEmpty || visible.IsEmpty || chosen.IsEmpty) return null;
        var area = Rect.Intersect(new Rect(chosen.X, chosen.Y, chosen.Width, chosen.Height), new Rect(visible.X, visible.Y, visible.Width, visible.Height));
        if (area.IsEmpty || area.Width < SmallestArea || area.Height < SmallestArea) return null;
        return new Rect((area.X - bounds.X) / bounds.Width, (area.Y - bounds.Y) / bounds.Height, area.Width / bounds.Width, area.Height / bounds.Height);
    }

    /// <summary>
    /// The thumbnail's source rectangle. Windows counts it from the top left of the window's rectangle, invisible border and all,
    /// while the size it reports for the picture (<paramref name="pictureWidth"/>) is that of the visible frame: less than the
    /// frame on screen only for a program that Windows stretches.
    /// </summary>
    internal static Int32Rect Source(Rect share, Int32Rect bounds, Int32Rect visible, int pictureWidth)
    {
        var stretch = visible.Width > 0 && pictureWidth > 0 ? pictureWidth / (double)visible.Width : 1;
        var (width, height) = (Math.Max(1, (int)Math.Round(bounds.Width * stretch)), Math.Max(1, (int)Math.Round(bounds.Height * stretch)));
        var x = Math.Clamp((int)Math.Round(share.X * width), 0, width - 1);
        var y = Math.Clamp((int)Math.Round(share.Y * height), 0, height - 1);
        return new(x, y, Math.Clamp((int)Math.Round(share.Width * width), 1, width - x), Math.Clamp((int)Math.Round(share.Height * height), 1, height - y));
    }

    internal static PipCorner NextCorner(IEnumerable<PipCorner> taken) =>
        Enum.GetValues<PipCorner>().Except(taken).FirstOrDefault(); // all taken: BottomRight, the first
}
