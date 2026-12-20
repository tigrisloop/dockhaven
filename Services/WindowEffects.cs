using System.Windows;

namespace Dockhaven.Services;

/// <summary>
/// The ways a window can open from, and close into, its dock tile: Genie (the original pouring curve) and five simpler ones. Each is a
/// pure shape: where a point of the window picture is at progress <c>p</c> (0 = the window itself, 1 = inside the tile).
/// </summary>
internal static class WindowEffects
{
    internal const string Genie = "genie", Zoom = "zoom", Fade = "fade", Slide = "slide", Flip = "flip", Ripple = "ripple";
    internal static readonly string[] All = [Genie, Zoom, Fade, Slide, Flip, Ripple];

    internal static string Clean(string? style) =>
        All.FirstOrDefault(known => string.Equals(known, style?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Genie;

    private static double Clamp01(double value) => Math.Clamp(value, 0, 1);
    private static double Lerp(double from, double to, double t) => from + (to - from) * t;
    private static double EaseIn(double t) => t * t * t;
    private static double EaseOut(double t) => 1 - Math.Pow(1 - t, 3);

    /// <summary>
    /// The place of the picture's point (<paramref name="u"/>, <paramref name="v"/>) (each 0 to 1 across the picture) at progress
    /// <paramref name="p"/>, for the styles other than Genie.
    /// </summary>
    internal static Point PointAt(string style, double p, Rect window, Rect tile, double u, double v)
    {
        p = Clamp01(p);
        var at = new Point(window.Left + window.Width * u, window.Top + window.Height * v);
        var windowCentre = new Point(window.Left + window.Width / 2, window.Top + window.Height / 2);
        var tileCentre = new Point(tile.Left + tile.Width / 2, tile.Top + tile.Height / 2);
        switch (style)
        {
            case Zoom:
            {
                var t = EaseIn(p);
                var rect = new Rect(Lerp(window.Left, tile.Left, t), Lerp(window.Top, tile.Top, t), Lerp(window.Width, tile.Width, t), Lerp(window.Height, tile.Height, t));
                return new Point(rect.Left + rect.Width * u, rect.Top + rect.Height * v);
            }
            case Fade:
            {
                var scale = Lerp(1, 0.94, EaseOut(p));
                return new Point(windowCentre.X + (at.X - windowCentre.X) * scale, windowCentre.Y + (at.Y - windowCentre.Y) * scale);
            }
            case Slide:
            {
                // A third of the way to the tile, a little smaller.
                var t = EaseIn(p) * 0.34;
                var scale = Lerp(1, 0.9, p);
                return new Point(windowCentre.X + (at.X - windowCentre.X) * scale + (tileCentre.X - windowCentre.X) * t,
                    windowCentre.Y + (at.Y - windowCentre.Y) * scale + (tileCentre.Y - windowCentre.Y) * t);
            }
            case Flip:
            {
                // Turns about its vertical middle line (width goes to a thin edge), then drops into the tile.
                var turn = Math.Cos(Math.Min(p / 0.62, 1) * Math.PI / 2);
                var drop = EaseIn(Clamp01((p - 0.5) / 0.5));
                var x = windowCentre.X + (at.X - windowCentre.X) * Math.Max(0.02, turn);
                var y = windowCentre.Y + (at.Y - windowCentre.Y) * Lerp(1, 0.9, p);
                return new Point(Lerp(x, tileCentre.X, drop), Lerp(y, tileCentre.Y, drop));
            }
            case Ripple:
            {
                // Shrinks into the tile while a wave runs down the picture.
                var t = EaseIn(p);
                var rect = new Rect(Lerp(window.Left, tile.Left, t), Lerp(window.Top, tile.Top, t), Lerp(window.Width, tile.Width, t), Lerp(window.Height, tile.Height, t));
                var wave = Math.Sin(v * Math.PI * 4 - p * Math.PI * 6) * Math.Sin(p * Math.PI) * window.Width * 0.035;
                return new Point(rect.Left + rect.Width * u + wave, rect.Top + rect.Height * v);
            }
            default:
                return at;
        }
    }

    /// <summary>The screen edge the dock is on, as seen from the window's side: the Genie pours toward it.</summary>
    internal enum Side { Bottom, Top, Left, Right }

    /// <summary>The edge of <paramref name="screen"/> nearest the tile's centre (the dock sits on it).</summary>
    internal static Side SideOf(Rect tile, Rect screen)
    {
        var x = tile.Left + tile.Width / 2;
        var y = tile.Top + tile.Height / 2;
        var best = (Side: Side.Bottom, Distance: screen.Bottom - y);
        foreach (var candidate in new[] { (Side.Top, y - screen.Top), (Side.Left, x - screen.Left), (Side.Right, screen.Right - x) })
            if (candidate.Item2 < best.Distance) best = (candidate.Item1, candidate.Item2);
        return best.Side;
    }

    // The Genie is drawn as if the dock were at the bottom; these turn the screen into that picture and back ("down" always points at the dock).
    private static Point Frame(Side side, Point p) => side switch { Side.Top => new Point(p.X, -p.Y), Side.Left => new Point(p.Y, -p.X), Side.Right => new Point(p.Y, p.X), _ => p };
    private static Point Unframe(Side side, Point p) => side switch { Side.Top => new Point(p.X, -p.Y), Side.Left => new Point(-p.Y, p.X), Side.Right => new Point(p.Y, p.X), _ => p };

    private static Rect FrameRect(Side side, Rect rect)
    {
        var a = Frame(side, rect.TopLeft);
        var b = Frame(side, rect.BottomRight);
        return new Rect(new Point(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)), new Point(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));
    }

    private static double Smooth(double t) => t * t * (3 - 2 * t);
    private static double EaseOutCubic(double t) => 1 - Math.Pow(1 - t, 3);
    private static double EaseInCubic(double t) => t * t * t;

    /// <summary>
    /// The Genie: the place of the picture's point (<paramref name="u"/>, <paramref name="v"/>) at progress <paramref name="p"/> when the window pours into
    /// <paramref name="tile"/> on the dock's edge <paramref name="side"/>. The near end runs ahead and narrows to the tile, the far end follows.
    /// </summary>
    internal static Point GeniePoint(double p, Rect window, Rect tile, double u, double v, Side side)
    {
        p = Clamp01(p);
        var w = FrameRect(side, window);
        var icon = FrameRect(side, tile);
        var q = Frame(side, new Point(window.Left + window.Width * u, window.Top + window.Height * v));
        var row = w.Height > 0 ? (q.Y - w.Top) / w.Height : 0;
        var column = w.Width > 0 ? (q.X - w.Left) / w.Width : 0;
        var bend = Smooth(Clamp01(p / 0.42));
        var bottomT = EaseOutCubic(Clamp01(p / 0.62));
        var topT = EaseInCubic(Clamp01((p - 0.16) / 0.84));
        var top = Lerp(w.Top, icon.Top, topT);
        var bottom = Lerp(w.Bottom, icon.Bottom, bottomT);
        var span = Math.Max(1, icon.Top - w.Top);
        var y = Lerp(top, bottom, row);
        var shape = bend * Smooth(Clamp01((y - w.Top) / span));
        var left = Lerp(w.Left, icon.Left, shape);
        var right = Lerp(w.Right, icon.Right, shape);
        return Unframe(side, new Point(Lerp(left, right, column), y));
    }

    /// <summary>How solid the picture is at progress <paramref name="p"/> (it ends faint for every style).</summary>
    internal static double OpacityAt(string style, double p)
    {
        p = Clamp01(p);
        return style switch
        {
            Fade => 1 - EaseIn(p),
            Slide => 1 - Clamp01((p - 0.3) / 0.7),
            Flip => p > 0.7 ? 1 - (p - 0.7) / 0.3 * 0.9 : 1,
            _ => p > 0.86 ? 1 - Clamp01((p - 0.86) / 0.14) * 0.85 : 1
        };
    }
}
