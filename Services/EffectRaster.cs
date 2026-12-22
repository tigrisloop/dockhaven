using System.Numerics;
using System.Runtime.CompilerServices;

namespace Dockhaven.Services;

/// <summary>
/// A small picture in memory (premultiplied BGRA) and the few smooth-edged shapes the dock effects need. One frame of an effect is drawn
/// here and handed to WPF as one picture, so a hundred moving particles cost WPF as much as one. Coordinates are DIPs; colours are 0xRRGGBB.
/// Nothing here allocates while drawing.
/// </summary>
internal sealed class EffectRaster
{
    private const int LutSize = 256;
    private static readonly byte[] Soft = Falloff(t => MathF.Pow(1 - t, 3));                                                    // even glow
    private static readonly byte[] Core = Falloff(t => 0.72f * MathF.Pow(1 - t, 14) + 0.28f * MathF.Pow(1 - t, 2.5f));          // bright point, faint halo
    private float[] _cover = [];

    internal int Width { get; private set; }
    internal int Height { get; private set; }
    /// <summary>Pixels per DIP.</summary>
    internal float Scale { get; private set; } = 1;
    /// <summary>Row by row, <see cref="Width"/> pixels in each.</summary>
    internal uint[] Pixels { get; private set; } = [];

    internal void Resize(int width, int height, float scale)
    {
        Scale = scale;
        if (width == Width && height == Height) return;
        (Width, Height, Pixels, _cover) = (width, height, new uint[width * height], new float[width + 2]);
    }

    internal void Clear() => Array.Clear(Pixels);

    private static byte[] Falloff(Func<float, float> shape)
    {
        var table = new byte[LutSize];
        for (var i = 0; i < LutSize; i++) table[i] = (byte)MathF.Round(255 * Math.Clamp(shape(i / (float)LutSize), 0, 1));
        return table;
    }

    // ---- Colours
    /// <summary>0xRRGGBB with an opacity, as one premultiplied pixel.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint Pack(uint rgb, float alpha)
    {
        var a = (uint)(Math.Clamp(alpha, 0, 1) * 255 + 0.5f);
        var m = a + (a >> 7);
        return a << 24 | ((rgb & 0xFF00FF) * m >> 8 & 0xFF00FF) | ((rgb & 0x00FF00) * m >> 8 & 0x00FF00);
    }

    internal static uint Mix(uint from, uint to, float t)
    {
        var m = (uint)(Math.Clamp(t, 0, 1) * 256);
        var n = 256 - m;
        return (((from & 0xFF00FF) * n + (to & 0xFF00FF) * m) >> 8 & 0xFF00FF) | (((from & 0x00FF00) * n + (to & 0x00FF00) * m) >> 8 & 0x00FF00);
    }

    /// <summary>A premultiplied pixel times coverage 0..256.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint Times(uint pixel, uint cover) =>
        ((pixel & 0xFF00FF) * cover >> 8 & 0xFF00FF) | ((pixel >> 8 & 0xFF00FF) * cover & 0xFF00FF00);

    /// <summary>Puts a premultiplied pixel over what is there.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Over(ref uint target, uint pixel) => target = target == 0 ? pixel : pixel + Times(target, 256 - (pixel >> 24));

    // ---- Shapes
    /// <summary>A soft round light; <paramref name="core"/> gives it a bright point in the middle.</summary>
    internal void Glow(float x, float y, float radius, uint rgb, float alpha, bool core = false, float flat = 1)
    {
        x *= Scale; y *= Scale;
        var r = radius * Scale;
        if (r < 1.2f) { alpha *= r / 1.2f; r = 1.2f; }
        if (alpha <= 0.004f) return;
        var ry = MathF.Max(r * flat, 0.8f);
        var pixel = Pack(rgb, alpha);
        var table = core ? Core : Soft;
        var stretch = r / ry;
        var scale = LutSize / (r * r);
        int top = Math.Max(0, (int)(y - ry)), bottom = Math.Min(Height - 1, (int)(y + ry));
        for (var py = top; py <= bottom; py++)
        {
            var dy = (py + 0.5f - y) * stretch;
            var half2 = r * r - dy * dy;
            if (half2 <= 0) continue;
            var half = MathF.Sqrt(half2);
            int left = Math.Max(0, (int)(x - half)), right = Math.Min(Width - 1, (int)(x + half));
            if (left > right) continue;
            var row = Pixels.AsSpan(py * Width + left, right - left + 1);
            var dx = left + 0.5f - x;
            for (var i = 0; i < row.Length; i++, dx++)
            {
                var t = (int)((dx * dx + dy * dy) * scale);
                if ((uint)t >= LutSize) continue;
                var cover = table[t];
                if (cover != 0) Over(ref row[i], Times(pixel, cover + 1u));
            }
        }
    }

    /// <summary>A filled ellipse with a smooth edge, or only its rim when <paramref name="rim"/> (its thickness) is set.</summary>
    internal void Disc(float x, float y, float radius, uint rgb, float alpha, float flat = 1, float rim = 0)
    {
        x *= Scale; y *= Scale; rim *= Scale;
        var r = radius * Scale;
        if (rim == 0 && r < 0.7f) { alpha *= r * r / 0.49f; r = 0.7f; }
        if (rim > 0 && rim < 1) { alpha *= rim; rim = 1; }
        if (alpha <= 0.004f || r <= 0) return;
        var pixel = Pack(rgb, alpha);
        var reach = r + 1;
        var ry = reach * flat + (1 - flat);
        int top = Math.Max(0, (int)(y - ry)), bottom = Math.Min(Height - 1, (int)(y + ry));
        int left = Math.Max(0, (int)(x - reach)), right = Math.Min(Width - 1, (int)(x + reach));
        for (var py = top; py <= bottom; py++)
        {
            var dy = (py + 0.5f - y) / flat;
            for (var px = left; px <= right; px++)
            {
                var dx = px + 0.5f - x;
                var d = MathF.Sqrt(dx * dx + dy * dy);
                // On a flat ellipse one pixel up or down is a longer way: the edge stays one pixel wide.
                var edge = flat >= 0.99f || d < 0.01f ? 1 : MathF.Sqrt(dx * dx + dy * dy / (flat * flat)) / d;
                var cover = rim > 0 ? rim / 2 + 0.5f - MathF.Abs(r - rim / 2 - d) / edge : (r - d) / edge + 0.5f;
                if (cover > 0) Over(ref Pixels[py * Width + px], Times(pixel, (uint)(MathF.Min(cover, 1) * 256)));
            }
        }
    }

    /// <summary>A line with round ends whose width, colour and opacity change from one end to the other (a streak, a tail, a thread).</summary>
    internal void Line(float x0, float y0, float x1, float y1, float width0, float width1, uint rgb0, float alpha0, uint rgb1, float alpha1)
    {
        x0 *= Scale; y0 *= Scale; x1 *= Scale; y1 *= Scale; width0 *= Scale; width1 *= Scale;
        if (width0 < 1) { alpha0 *= width0; width0 = 1; }
        if (width1 < 1) { alpha1 *= width1; width1 = 1; }
        if (alpha0 <= 0.004f && alpha1 <= 0.004f) return;
        float dx = x1 - x0, dy = y1 - y0, length2 = MathF.Max(dx * dx + dy * dy, 0.0001f), length = MathF.Sqrt(length2);
        var reach = MathF.Max(width0, width1) / 2 + 0.5f;
        var flat = MathF.Abs(dx) >= MathF.Abs(dy);                       // walk along the longer side
        float from = flat ? MathF.Min(x0, x1) : MathF.Min(y0, y1), to = flat ? MathF.Max(x0, x1) : MathF.Max(y0, y1);
        int first = Math.Max(0, (int)(from - reach)), last = Math.Min((flat ? Width : Height) - 1, (int)(to + reach));
        var slope = flat ? dy / dx : dx / dy;
        if (float.IsNaN(slope)) slope = 0;
        var across = reach * MathF.Sqrt(1 + slope * slope);
        var other = (flat ? Height : Width) - 1;
        var oneColour = rgb0 == rgb1;
        for (var a = first; a <= last; a++)
        {
            var middle = flat ? y0 + (Math.Clamp(a + 0.5f, from, to) - x0) * slope : x0 + (Math.Clamp(a + 0.5f, from, to) - y0) * slope;
            int low = Math.Max(0, (int)(middle - across)), high = Math.Min(other, (int)(middle + across));
            for (var b = low; b <= high; b++)
            {
                float px = (flat ? a : b) + 0.5f - x0, py = (flat ? b : a) + 0.5f - y0;
                var t = (px * dx + py * dy) / length2;
                float distance;
                if (t is >= 0 and <= 1) distance = MathF.Abs(px * dy - py * dx) / length;
                else
                {
                    t = t < 0 ? 0 : 1;
                    float ex = px - dx * t, ey = py - dy * t;
                    distance = MathF.Sqrt(ex * ex + ey * ey);
                }
                var cover = (width0 + (width1 - width0) * t) / 2 + 0.5f - distance;
                if (cover <= 0) continue;
                var alpha = (alpha0 + (alpha1 - alpha0) * t) * MathF.Min(cover, 1);
                if (alpha > 0.004f) Over(ref Pixels[flat ? b * Width + a : a * Width + b], Pack(oneColour ? rgb0 : Mix(rgb0, rgb1, t), alpha));
            }
        }
    }

    /// <summary>A filled shape with smooth edges; the colour runs from the shape's top to its bottom.</summary>
    internal void Fill(ReadOnlySpan<Vector2> shape, uint topRgb, float topAlpha, uint bottomRgb, float bottomAlpha)
    {
        const int Sub = 4;                                                // looks at four lines in each pixel row
        float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
        foreach (var point in shape)
        {
            minX = MathF.Min(minX, point.X); maxX = MathF.Max(maxX, point.X);
            minY = MathF.Min(minY, point.Y); maxY = MathF.Max(maxY, point.Y);
        }
        minX *= Scale; maxX *= Scale; minY *= Scale; maxY *= Scale;
        int left = Math.Max(0, (int)minX), right = Math.Min(Width - 1, (int)maxX), top = Math.Max(0, (int)minY), bottom = Math.Min(Height - 1, (int)maxY);
        if (left > right || top > bottom || !(maxX - minX < 1e5f)) return;
        Span<float> crossings = stackalloc float[32];
        var cover = _cover.AsSpan(left, right - left + 2);
        var solid = Pack(topRgb, topAlpha);
        var gradient = topRgb != bottomRgb || topAlpha != bottomAlpha;
        for (var py = top; py <= bottom; py++)
        {
            cover.Clear();
            for (var sub = 0; sub < Sub; sub++)
            {
                var y = py + (sub + 0.5f) / Sub;
                var count = 0;
                var previous = shape[^1] * Scale;
                foreach (var raw in shape)
                {
                    var point = raw * Scale;
                    if (previous.Y <= y != point.Y <= y && count < crossings.Length)
                    {
                        var x = previous.X + (y - previous.Y) / (point.Y - previous.Y) * (point.X - previous.X);
                        var at = count++;
                        for (; at > 0 && crossings[at - 1] > x; at--) crossings[at] = crossings[at - 1];
                        crossings[at] = x;
                    }
                    previous = point;
                }
                for (var pair = 0; pair + 1 < count; pair += 2)
                {
                    float a = MathF.Max(crossings[pair], left) - left, b = MathF.Min(crossings[pair + 1], right + 1) - left;
                    if (b <= a) continue;
                    int first = (int)a, last = (int)b;
                    if (first == last) { cover[first] += (b - a) / Sub; continue; }
                    cover[first] += (first + 1 - a) / Sub;
                    for (var i = first + 1; i < last; i++) cover[i] += 1f / Sub;
                    cover[last] += (b - last) / Sub;
                }
            }
            var t = maxY - minY < 0.01f ? 0 : (py + 0.5f - minY) / (maxY - minY);
            var pixel = gradient ? Pack(Mix(topRgb, bottomRgb, t), topAlpha + (bottomAlpha - topAlpha) * t) : solid;
            var row = Pixels.AsSpan(py * Width + left, right - left + 1);
            for (var i = 0; i < row.Length; i++)
                if (cover[i] > 0.004f) Over(ref row[i], Times(pixel, (uint)(MathF.Min(cover[i], 1) * 256)));
        }
    }

    internal void Fill(ReadOnlySpan<Vector2> shape, uint rgb, float alpha) => Fill(shape, rgb, alpha, rgb, alpha);

    /// <summary>An upright box with smooth edges.</summary>
    internal void Box(float x, float y, float width, float height, uint rgb, float alpha) => Box(x, y, width, height, rgb, alpha, rgb, alpha);

    internal void Box(float x, float y, float width, float height, uint topRgb, float topAlpha, uint bottomRgb, float bottomAlpha)
    {
        float x0 = x * Scale, x1 = (x + width) * Scale, y0 = y * Scale, y1 = (y + height) * Scale;
        int left = Math.Max(0, (int)x0), right = Math.Min(Width - 1, (int)MathF.Ceiling(x1) - 1), top = Math.Max(0, (int)y0), bottom = Math.Min(Height - 1, (int)MathF.Ceiling(y1) - 1);
        for (var py = top; py <= bottom; py++)
        {
            var t = (py + 0.5f - y0) / MathF.Max(y1 - y0, 0.01f);
            var pixel = Pack(Mix(topRgb, bottomRgb, t), topAlpha + (bottomAlpha - topAlpha) * t);
            var tall = MathF.Min(py + 1, y1) - MathF.Max(py, y0);
            if (pixel >> 24 == 0) continue;
            var middle = tall >= 1 ? pixel : Times(pixel, (uint)(MathF.Max(tall, 0) * 256));
            var row = Pixels.AsSpan(py * Width, Width);
            for (var px = left; px <= right; px++)
            {
                if (px >= x0 && px + 1 <= x1) { Over(ref row[px], middle); continue; }
                var cover = MathF.Min(px + 1, x1) - MathF.Max(px, x0);
                if (cover > 0) Over(ref row[px], Times(middle, (uint)(MathF.Min(cover, 1) * 256)));
            }
        }
    }

    /// <summary>Fills everything below a line given as one height (in pixels) per pixel column, with a bright crest.</summary>
    internal void Below(ReadOnlySpan<float> tops, uint rgb, float alpha, float deepAlpha, uint crestRgb, float crestAlpha)
    {
        var highest = float.MaxValue;
        foreach (var top in tops) highest = MathF.Min(highest, top);
        var crest = 1.6f * Scale;
        for (var py = Math.Max(0, (int)highest); py < Height; py++)
        {
            var body = Pack(rgb, alpha + (deepAlpha - alpha) * Math.Clamp((py - highest) / MathF.Max(Height - highest, 1), 0, 1));
            var row = Pixels.AsSpan(py * Width, Width);
            for (var px = 0; px < row.Length; px++)
            {
                var depth = py + 1 - tops[px];
                if (depth <= 0) continue;
                Over(ref row[px], depth >= 1 ? body : Times(body, (uint)(depth * 256)));
                if (depth < crest) Over(ref row[px], Pack(crestRgb, crestAlpha * (depth < 1 ? depth : 1 - (depth - 1) / crest)));
            }
        }
    }

    /// <summary>A one-colour stamp (a letter) given as its opacity per pixel; x and y are pixels.</summary>
    internal void Stamp(byte[] mask, int width, int x, int y, uint rgb, float alpha)
    {
        if (alpha <= 0.01f) return;
        var pixel = Pack(rgb, alpha);
        int left = Math.Max(0, -x), right = Math.Min(width, Width - x), height = mask.Length / width;
        if (left >= right) return;
        for (int line = Math.Max(0, -y), end = Math.Min(height, Height - y); line < end; line++)
        {
            var from = mask.AsSpan(line * width + left, right - left);
            var row = Pixels.AsSpan((y + line) * Width + x + left, from.Length);
            for (var i = 0; i < from.Length; i++) if (from[i] != 0) Over(ref row[i], Times(pixel, from[i] + 1u));
        }
    }

    /// <summary>Fills this picture with a smaller one, smoothly stretched. Clouds are worked out small, which is many times cheaper, and look the same.</summary>
    internal void Stretch(EffectRaster small)
    {
        var step = small.Scale / Scale;
        if (_blend.Length < small.Width + 1) _blend = new uint[small.Width + 1];
        for (var py = 0; py < Height; py++)
        {
            var y = Math.Clamp((py + 0.5f) * step - 0.5f, 0, small.Height - 1);
            var top = (int)y;
            var part = (uint)((y - top) * 256);
            var above = small.Pixels.AsSpan(top * small.Width, small.Width);
            var below = small.Pixels.AsSpan(Math.Min(top + 1, small.Height - 1) * small.Width, small.Width);
            for (var i = 0; i < above.Length; i++) _blend[i] = Between(above[i], below[i], part);
            _blend[small.Width] = _blend[small.Width - 1];
            var row = Pixels.AsSpan(py * Width, Width);
            var line = _blend.AsSpan(0, small.Width + 1);
            int x = (int)((0.5f * step - 0.5f) * 65536), move = (int)(step * 65536), last = (small.Width - 1) << 16;
            for (var px = 0; px < row.Length; px++, x += move)
            {
                var at = Math.Clamp(x, 0, last);
                row[px] = Between(line[at >> 16], line[(at >> 16) + 1], (uint)(at >> 8 & 255));
            }
        }
    }

    private uint[] _blend = [];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Between(uint a, uint b, uint part) => a == b ? a : Times(a, 256 - part) + Times(b, part);

    /// <summary>Rounds the four corners, so nothing shows outside the dock's own shape.</summary>
    internal void RoundCorners(float radius)
    {
        var r = MathF.Min(radius * Scale, MathF.Min(Width, Height) / 2f);
        for (var y = 0; y < (int)r; y++)
            for (var x = 0; x < (int)r; x++)
            {
                float dx = r - x - 0.5f, dy = r - y - 0.5f;
                var cover = r - MathF.Sqrt(dx * dx + dy * dy) + 0.5f;
                if (cover >= 1) break;
                var part = (uint)(MathF.Max(cover, 0) * 256);
                int top = y * Width, bottom = (Height - 1 - y) * Width, far = Width - 1 - x;
                Pixels[top + x] = Times(Pixels[top + x], part);
                Pixels[top + far] = Times(Pixels[top + far], part);
                Pixels[bottom + x] = Times(Pixels[bottom + x], part);
                Pixels[bottom + far] = Times(Pixels[bottom + far], part);
            }
    }

    // ---- Smooth noise for the cloud-like effects
    private static readonly byte[] Hash = MakeHash();

    private static byte[] MakeHash()
    {
        var table = new byte[512];
        for (var i = 0; i < 256; i++) table[i] = (byte)i;
        new Random(7).Shuffle(table.AsSpan(0, 256));
        table.AsSpan(0, 256).CopyTo(table.AsSpan(256));
        return table;
    }

    /// <summary>Smooth noise, 0 to 1, that changes slowly with z (time).</summary>
    internal static float Noise(float x, float y, float z)
    {
        int xi = (int)MathF.Floor(x), yi = (int)MathF.Floor(y), zi = (int)MathF.Floor(z);
        float u = x - xi, v = y - yi, w = z - zi;
        u = u * u * (3 - 2 * u); v = v * v * (3 - 2 * v); w = w * w * (3 - 2 * w);
        int near = Hash[zi & 255], far = Hash[zi + 1 & 255];
        var a = Plane(near); var b = Plane(far);
        return (a + (b - a) * w) / 255;

        float Plane(int z0)
        {
            int left = Hash[(xi & 255) + z0], right = Hash[(xi + 1 & 255) + z0], up = yi & 255, down = yi + 1 & 255;
            float p = Hash[left + up], q = Hash[right + up], r = Hash[left + down], s = Hash[right + down];
            p += (q - p) * u; r += (s - r) * u;
            return p + (r - p) * v;
        }
    }
}
