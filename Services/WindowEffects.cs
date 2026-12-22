using System.Windows;
using System.Windows.Media.Media3D;

namespace Dockhaven.Services;

/// <summary>
/// The ways a window can open from, and close into, its dock tile: Genie (the original pouring curve) and nineteen others. Each is a
/// pure shape: where a point of the window picture is at progress <c>p</c> (0 = the window itself, 1 = inside the tile).
/// </summary>
internal static class WindowEffects
{
    internal const string Genie = "genie", Zoom = "zoom", Fade = "fade", Slide = "slide", Flip = "flip", Ripple = "ripple";
    internal const string Swirl = "swirl", Fold = "fold", Accordion = "accordion", Curl = "curl", Elastic = "elastic", Blackhole = "blackhole", Tornado = "tornado";
    internal const string Origami = "origami", Wave = "wave", Drop = "drop", Blinds = "blinds", Shutter = "shutter", Shatter = "shatter", Tv = "tv";
    internal static readonly string[] All = [Genie, Zoom, Fade, Slide, Flip, Ripple,
        Swirl, Fold, Accordion, Curl, Elastic, Blackhole, Tornado, Origami, Wave, Drop, Blinds, Shutter, Shatter, Tv];

    /// <summary>
    /// How many separate pieces (across, down) the picture breaks into for a style; (1, 1) is one sheet. A piece is one rigid rectangle of the mesh,
    /// so the gaps between pieces really are see-through.
    /// </summary>
    internal static (int Across, int Down) PiecesOf(string style) => style switch { Blinds => (1, 8), Shutter => (6, 1), Shatter => (6, 5), _ => (1, 1) };

    internal static string Clean(string? style) =>
        All.FirstOrDefault(known => string.Equals(known, style?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Genie;

    private static double Clamp01(double value) => Math.Clamp(value, 0, 1);
    private static double Lerp(double from, double to, double t) => from + (to - from) * t;
    private static double EaseIn(double t) => t * t * t;
    private static double EaseOut(double t) => 1 - Math.Pow(1 - t, 3);

    /// <summary>
    /// The place of the picture's point (<paramref name="u"/>, <paramref name="v"/>) (each 0 to 1 across the picture) at progress
    /// <paramref name="p"/>, for a dock on the edge <paramref name="side"/>. Z does not move the point on screen: it only says which part of a
    /// folded picture is on top.
    /// </summary>
    internal static Point3D PointAt(string style, double p, Rect window, Rect tile, double u, double v, Side side = Side.Bottom)
    {
        // The most used style works out nothing it does not need (this runs for every point of every frame).
        if (style == Genie) return Flat(GeniePoint(p, window, tile, u, v, side));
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
                return new Point3D(rect.Left + rect.Width * u, rect.Top + rect.Height * v, 0);
            }
            case Fade:
            {
                var scale = Lerp(1, 0.94, EaseOut(p));
                return new Point3D(windowCentre.X + (at.X - windowCentre.X) * scale, windowCentre.Y + (at.Y - windowCentre.Y) * scale, 0);
            }
            case Slide:
            {
                // A third of the way to the tile, a little smaller.
                var t = EaseIn(p) * 0.34;
                var scale = Lerp(1, 0.9, p);
                return new Point3D(windowCentre.X + (at.X - windowCentre.X) * scale + (tileCentre.X - windowCentre.X) * t,
                    windowCentre.Y + (at.Y - windowCentre.Y) * scale + (tileCentre.Y - windowCentre.Y) * t, 0);
            }
            case Flip:
            {
                // Turns about its vertical middle line (width goes to a thin edge), then drops into the tile.
                var turn = Math.Cos(Math.Min(p / 0.62, 1) * Math.PI / 2);
                var drop = EaseIn(Clamp01((p - 0.5) / 0.5));
                var x = windowCentre.X + (at.X - windowCentre.X) * Math.Max(0.02, turn);
                var y = windowCentre.Y + (at.Y - windowCentre.Y) * Lerp(1, 0.9, p);
                return new Point3D(Lerp(x, tileCentre.X, drop), Lerp(y, tileCentre.Y, drop), 0);
            }
            case Ripple:
            {
                // Shrinks into the tile while a wave runs down the picture.
                var t = EaseIn(p);
                var rect = new Rect(Lerp(window.Left, tile.Left, t), Lerp(window.Top, tile.Top, t), Lerp(window.Width, tile.Width, t), Lerp(window.Height, tile.Height, t));
                var wave = Math.Sin(v * Math.PI * 4 - p * Math.PI * 6) * Math.Sin(p * Math.PI) * window.Width * 0.035;
                return new Point3D(rect.Left + rect.Width * u + wave, rect.Top + rect.Height * v, 0);
            }
            default:
                return Shaped(style, p, window, tile, u, v, side);
        }
    }

    private static Point3D Flat(Point point) => new(point.X, point.Y, 0);
    private static double Phase(double p, double from, double to) => Clamp01((p - from) / (to - from));
    private static Point Turn(Point point, Point about, double angle, double scale)
    {
        var (sin, cos) = Math.SinCos(angle);
        var x = (point.X - about.X) * scale;
        var y = (point.Y - about.Y) * scale;
        return new Point(about.X + x * cos - y * sin, about.Y + x * sin + y * cos);
    }

    // The same "random" number for a piece every time.
    private static double Hash(int n) { var x = Math.Sin(n * 12.9898 + 4.1) * 43758.5453; return x - Math.Floor(x); }

    private static double Bounce(double t)
    {
        const double n = 7.5625, d = 2.75;
        if (t < 1 / d) return n * t * t;
        if (t < 2 / d) return n * (t -= 1.5 / d) * t + 0.75;
        if (t < 2.5 / d) return n * (t -= 2.25 / d) * t + 0.9375;
        return n * (t -= 2.625 / d) * t + 0.984375;
    }

    private static int Piece(double at, int count) => Math.Min(count - 1, (int)Math.Floor(at * count + 1e-9));

    /// <summary>
    /// The later styles. Each bends the window into a shape, then "lands" it: at <c>land</c> = 1 the point is exactly at its place in the tile.
    /// The ones that lean toward the dock are worked out as if it were at the bottom (<c>x</c>, <c>y</c>: the point in that picture, y = 1 nearest
    /// the dock) and turned back.
    /// </summary>
    private static Point3D Shaped(string style, double p, Rect window, Rect tile, double u, double v, Side side)
    {
        var at = new Point(window.Left + window.Width * u, window.Top + window.Height * v);
        var centre = new Point(window.Left + window.Width / 2, window.Top + window.Height / 2);
        var w = FrameRect(side, window);
        var icon = FrameRect(side, tile);
        var q = Frame(side, at);
        var x = w.Width > 0 ? (q.X - w.Left) / w.Width : 0;
        var y = w.Height > 0 ? (q.Y - w.Top) / w.Height : 0;
        Point Framed(double fx, double fy) => Unframe(side, new Point(fx, fy));

        var shape = at;
        double land = 0, depth = 0;
        switch (style)
        {
            case Swirl:
            {
                // A whirlpool: the middle turns faster than the rim.
                var k = Smooth(p);
                var reach = 2 * Math.Sqrt((u - 0.5) * (u - 0.5) * 0.5 + (v - 0.5) * (v - 0.5) * 0.5);
                shape = Turn(at, centre, k * Math.PI * (3.2 - 2.2 * reach), 1 - 0.5 * k);
                land = EaseIn(Phase(p, 0.2, 1));
                break;
            }
            case Blackhole:
            {
                // The points nearest the tile are sucked in first, so the picture stretches into a tail.
                var hole = new Point(tile.Left + tile.Width / 2, tile.Top + tile.Height / 2);
                var far = new Point(Math.Max(Math.Abs(window.Left - hole.X), Math.Abs(window.Right - hole.X)), Math.Max(Math.Abs(window.Top - hole.Y), Math.Abs(window.Bottom - hole.Y)));
                var wait = Math.Min(1, (at - hole).Length / Math.Max(1, ((Vector)far).Length)) * 0.55;
                land = EaseIn(Phase(p, wait, wait + 0.45));
                var bend = Math.Sin(land * Math.PI) * 0.22;
                shape = new Point(at.X - (at.Y - hole.Y) * bend, at.Y + (at.X - hole.X) * bend);
                break;
            }
            case Tornado:
            {
                // A twisting funnel, narrow at the dock end, that snakes as it goes.
                var k = Smooth(Phase(p, 0, 0.45));
                var twist = k * Math.PI * (y * 2 + p * 3);
                var width = Lerp(1, 0.08 + 0.7 * (1 - y) * (1 - y), k);
                var middle = Lerp(w.Left + w.Width / 2, icon.Left + icon.Width / 2, k * y);
                var snake = Math.Sin(y * Math.PI * 2 + p * 12) * Math.Sin(p * Math.PI) * w.Width * 0.09;
                shape = Framed(middle + (x - 0.5) * w.Width * width * Math.Cos(twist) + snake, q.Y);
                depth = (x - 0.5) * Math.Sin(twist);
                land = EaseIn(Phase(p, 0.4, 1));
                break;
            }
            case Fold:
            {
                // In half toward the dock, then in half again sideways.
                var first = Math.PI * Smooth(Phase(p, 0, 0.36));
                var second = Math.PI * Smooth(Phase(p, 0.3, 0.66));
                var fx = x;
                var fy = y;
                if (y < 0.5) { fy = 0.5 - (0.5 - y) * Math.Cos(first); fx = 0.5 + (x - 0.5) * (1 + 0.3 * Math.Sin(first) * (0.5 - y)); depth += 1; }
                if (x < 0.5) { fx = 0.5 - (0.5 - fx) * Math.Cos(second); fy += (fy - 0.5) * 0.3 * Math.Sin(second) * (0.5 - x); depth += 2; }
                shape = Framed(w.Left + w.Width * fx, w.Top + w.Height * fy);
                land = EaseIn(Phase(p, 0.55, 1));
                break;
            }
            case Accordion:
            {
                // Pleats: the picture squeezes toward the dock while its sides go in and out.
                var squeeze = Lerp(1, 0.3, Smooth(Phase(p, 0, 0.6)));
                var pleat = Math.Abs((y * 4 - Math.Floor(y * 4)) * 2 - 1);
                var amount = Math.Sin(Math.PI * Phase(p, 0, 0.9));
                shape = Framed(w.Left + w.Width * (0.5 + (x - 0.5) * (1 - 0.3 * amount * pleat)), w.Bottom - w.Height * (1 - y) * squeeze);
                land = EaseIn(Phase(p, 0.45, 1));
                break;
            }
            case Curl:
            {
                // A page rolled up from the corner farthest from the dock.
                var along = new Vector(0.24, 0.971);
                var length = Math.Max(1, w.Width * along.X + w.Height * along.Y);
                var s = (q.X - w.Left) * along.X + (q.Y - w.Top) * along.Y;
                var front = Math.Min(length * 0.9, w.Height * along.Y) * Smooth(Phase(p, 0, 0.7)); // the roll stops at the window's near edge
                var rolled = front - s;
                if (rolled > 0)
                {
                    var radius = length * 0.08;
                    var move = front - radius * (1 - rolled / length * 0.35) * Math.Sin(rolled / radius) - s;
                    shape = Framed(q.X + along.X * move, q.Y + along.Y * move);
                    depth = 1 - Math.Cos(rolled / radius) + rolled / length;
                }
                land = EaseIn(Phase(p, 0.5, 1));
                break;
            }
            case Origami:
            {
                // The four corners fold into the middle, and the diamond turns as it goes.
                var nx = 2 * u - 1;
                var ny = 2 * v - 1;
                var past = Math.Max(0, Math.Abs(nx) + Math.Abs(ny) - 1) * (1 - Math.Cos(Math.PI * Smooth(Phase(p, 0, 0.4)))) / 2;
                var folded = new Point(centre.X + (nx - Math.Sign(nx) * past) * window.Width / 2, centre.Y + (ny - Math.Sign(ny) * past) * window.Height / 2);
                var k = Smooth(Phase(p, 0.32, 0.75));
                shape = Turn(folded, centre, k * Math.PI, 1 - 0.35 * k);
                depth = past > 0 ? 1 : 0;
                land = EaseIn(Phase(p, 0.55, 1));
                break;
            }
            case Elastic:
            {
                // Jelly: it shrinks while it stretches one way and then the other, and its sides bulge.
                var t = EaseIn(p);
                var rect = new Rect(Lerp(window.Left, tile.Left, t), Lerp(window.Top, tile.Top, t), Lerp(window.Width, tile.Width, t), Lerp(window.Height, tile.Height, t));
                var envelope = Math.Sin(p * Math.PI);
                var squash = Math.Sin(p * Math.PI * 6) * envelope * 0.3;
                shape = new Point(rect.Left + rect.Width * (0.5 + (u - 0.5) * (1 + squash + 0.2 * Math.Sin(v * Math.PI) * Math.Sin(p * Math.PI * 9) * envelope)),
                    rect.Top + rect.Height * (0.5 + (v - 0.5) * (1 - squash + 0.2 * Math.Sin(u * Math.PI) * Math.Cos(p * Math.PI * 9) * envelope)));
                break;
            }
            case Drop:
            {
                // It shrinks to a card, hops up, falls onto the dock, bounces and squashes, then slips in.
                var scale = Lerp(1, 0.32, Smooth(Phase(p, 0, 0.3)));
                var fall = Phase(p, 0.3, 1);
                var squash = 0.0;
                foreach (var hit in (ReadOnlySpan<double>)[1 / 2.75, 2 / 2.75, 2.5 / 2.75])
                    squash += Math.Max(0, 1 - Math.Abs(fall - hit) / 0.07) * (hit < 0.5 ? 0.35 : 0.18);
                var high = Math.Max(icon.Bottom - w.Height * 0.95, w.Top + w.Height * 0.32); // the card never hops off the far side of the screen
                var floor = p < 0.3 ? Lerp(w.Bottom, high, Smooth(p / 0.3)) : Lerp(high, icon.Bottom, Bounce(fall));
                var middle = Lerp(w.Left + w.Width / 2, icon.Left + icon.Width / 2, Smooth(p));
                shape = Framed(middle + (x - 0.5) * w.Width * scale * (1 + squash), floor - (1 - y) * w.Height * scale * (1 - squash));
                land = EaseIn(Phase(p, 0.84, 1));
                break;
            }
            case Wave:
            {
                // A flag: it ripples, and one side pours into the dock before the other.
                var swell = Math.Sin(x * Math.PI * 3 - p * 9) * Math.Sin(p * Math.PI) * 0.12;
                shape = Framed(q.X, q.Y + swell * w.Height);
                land = EaseIn(Phase(p, x * 0.35, x * 0.35 + 0.65));
                break;
            }
            case Blinds:
            {
                // Venetian blinds: eight slats turn edge-on from the top one down.
                var slat = Piece(v, 8);
                var k = Smooth(Phase(p, slat * 0.035, slat * 0.035 + 0.4));
                var middle = window.Top + window.Height * (slat + 0.5) / 8;
                shape = new Point(at.X + (slat % 2 == 0 ? 1 : -1) * k * window.Width * 0.05, middle + (at.Y - middle) * Math.Cos(k * Math.PI * 0.42));
                land = EaseIn(Phase(p, 0.45, 1));
                break;
            }
            case Shutter:
            {
                // Six upright strips part, then drop into the dock one after another.
                var strip = Piece(u, 6);
                var turn = side == Side.Right ? 5 - strip : strip; // the strip nearest a side dock goes first, so none passes through the others
                var middle = window.Left + window.Width * (strip + 0.5) / 6;
                var thin = new Point(middle + (at.X - middle) * Lerp(1, 0.72, Smooth(Phase(p, 0, 0.18))), at.Y);
                var f = Frame(side, thin);
                shape = Framed(f.X, f.Y - Math.Sin(Math.PI * Phase(p, turn * 0.09, turn * 0.09 + 0.4)) * w.Height * 0.09);
                land = EaseIn(Phase(p, 0.15 + turn * 0.09, 0.55 + turn * 0.09));
                break;
            }
            case Shatter:
            {
                // Thirty shards burst apart, spinning, then are drawn in one by one.
                var shard = Piece(v, 5) * 6 + Piece(u, 6);
                var own = new Point(window.Left + window.Width * (Piece(u, 6) + 0.5) / 6, window.Top + window.Height * (Piece(v, 5) + 0.5) / 5);
                var burst = EaseOut(Phase(p, 0, 0.62));
                var spun = Turn(at, own, (Hash(shard) - 0.5) * 2.4 * burst, 1 - 0.15 * burst);
                shape = spun + (own - centre) * burst * (0.15 + 0.3 * Hash(shard + 31)) + new Vector((Hash(shard + 67) - 0.5) * window.Width * 0.07, 0) * burst;
                depth = Hash(shard + 5);
                var wait = 0.35 + Hash(shard + 97) * 0.2;
                land = EaseIn(Phase(p, wait, wait + 0.45));
                break;
            }
            case Tv:
            {
                // An old screen switching off: down to a line, then to a dot, and the dot flies to the dock.
                var line = EaseOut(Phase(p, 0, 0.34));
                var dot = Smooth(Phase(p, 0.34, 0.62));
                shape = new Point(centre.X + (at.X - centre.X) * (1 + 0.1 * Math.Sin(line * Math.PI / 2)) * Lerp(1, 0.07, dot),
                    centre.Y + (at.Y - centre.Y) * Lerp(1, 0.024, line));
                land = EaseIn(Phase(p, 0.62, 1));
                break;
            }
        }

        return new Point3D(Lerp(shape.X, tile.Left + tile.Width * u, land), Lerp(shape.Y, tile.Top + tile.Height * v, land), depth);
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
