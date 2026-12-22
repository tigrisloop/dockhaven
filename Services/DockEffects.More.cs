using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dockhaven.Services;

/// <summary>Ten more effects: aurora, sakura petals, autumn leaves, embers, an equalizer, matrix rain, waves, sparkles, mist and paper lanterns.</summary>
internal sealed partial class DockParticleEffect
{
    // ---- Aurora: hanging curtains of light with fine upright rays, green at the hem and violet above, that sway and breathe.
    private void Aurora()
    {
        ReadOnlySpan<uint> hems = [Ink(0x4DFFB0), Ink(0x3FE9D8), Ink(0x7CFF9E)], tips = [Ink(0x4E7BFF), Ink(0xB266FF), Ink(0xE85CC8)];
        var tall = H > W * 1.5f;
        var curtains = tall ? (int)Math.Clamp(H / 95, 3, 12) : 3;
        var reach = tall ? 100 : H;
        var t = _time * 0.02f;
        const float scale = 0.5f;
        var small = Small(scale);
        for (var c = 0; c < curtains; c++)
        {
            uint hem = hems[c % 3], tip = tips[c % 3];
            for (var px = 0; px < small.Width; px++)
            {
                var x = px / scale;
                var sway = EffectRaster.Noise(x * 0.006f + c * 13, t * 0.55f, c * 5.5f) - 0.5f;
                var glow = EffectRaster.Noise(x * 0.0085f - t * 0.32f + c * 31, c * 9, t * 0.5f);     // where this curtain is lit at all
                glow = Math.Clamp((glow - 0.28f) * 2.1f, 0, 1);
                if (glow <= 0.01f) continue;
                var ray = 0.45f + 0.55f * EffectRaster.Noise((x + sway * 90) * 0.11f + c * 7, t * 0.9f, c + t * 0.7f);
                var foot = (tall ? (c + 1) * H / curtains : H * (0.98f - c * 0.13f)) + sway * reach * 0.5f;
                var length = reach * (0.55f + 0.5f * ray);
                var power = glow * ray * 0.78f;
                int bottom = Math.Min(small.Height - 1, (int)((foot + 4) * scale)), top = Math.Max(0, (int)((foot - length) * scale));
                for (var py = top; py <= bottom; py++)
                {
                    var up = (foot - (py + 0.5f) / scale) / length;                                 // 0 at the hem, 1 at the tip
                    var light = up < 0 ? 1 + up * length / 4 : (1 - up) * (1 - up);
                    if (light <= 0.01f) continue;
                    EffectRaster.Over(ref small.Pixels[py * small.Width + px], EffectRaster.Pack(EffectRaster.Mix(hem, tip, up * 1.25f), power * light));
                }
            }
        }
        _raster.Stretch(small);
    }

    // ---- Sakura and autumn leaves: petals and leaves that tumble and sway on their way down.
    private static readonly Vector2[] Petal = Outline("M0,7 C-5.5,4 -7,-2.5 -3.2,-7 L0,-4.6 L3.2,-7 C7,-2.5 5.5,4 0,7 Z");
    private static readonly Vector2[] PetalHeart = Outline("M0,6.5 C-2.2,4 -2,0.5 0,-2.5 C2,0.5 2.2,4 0,6.5 Z");
    private static readonly Vector2[] Leaf = Outline("M0,-9 C5.5,-6 6.5,1 0.5,7 L0.5,11 L-0.5,11 L-0.5,7 C-6.5,1 -5.5,-6 0,-9 Z");
    private static readonly Vector2[] Maple = Outline("M0,-10 L2,-6 L4.4,-7.2 L4,-2.6 L6.4,-4.8 L7.2,-3 L10,-3.4 L8.4,-0.4 L9.6,0.8 L4.6,4.6 L5,6.2 L0.5,5.6 L0.6,11 L-0.6,11 L-0.5,5.6 L-5,6.2 L-4.6,4.6 L-9.6,0.8 L-8.4,-0.4 L-10,-3.4 L-7.2,-3 L-6.4,-4.8 L-4,-2.6 L-4.4,-7.2 L-2,-6 Z");
    private static readonly uint[] SakuraColours = [0xFFC4D6, 0xFFAAC8, 0xFFDEE8, 0xFA96B9];
    private static readonly uint[] SakuraDeep = [0xF58FB4, 0xFF7BA8, 0xF9ACC8, 0xE8608F];     // on a light dock
    private static readonly uint[] AutumnColours = [0xE87524, 0xCC4A1C, 0xF0A828, 0xB4622A];

    private void Sakura() => Petals(sakura: true);
    private void Leaves() => Petals(sakura: false);

    private void Petals(bool sakura)
    {
        Wind();
        for (var wanted = Room(sakura ? 2300 : 2900, 10, 48); _count < wanted;)
        {
            ref var p = ref Spawn();
            p.Rgb = (sakura ? _light ? SakuraDeep : SakuraColours : AutumnColours)[Dice.Next(4)];
            p.Size = sakura ? Roll(0.55f, 1) : Roll(0.6f, 1.05f);
            (p.X, p.Y, p.Phase, p.Spin, p.Aux) = (Roll(0, W), Roll(-H * 0.3f, H), Turn(), Roll(0.05f, 0.12f), Turn());
            p.VY = Roll(sakura ? 0.45f : 0.65f, sakura ? 0.95f : 1.2f);
            p.VX = Roll(-0.02f, 0.02f);
            p.Kind = sakura ? 0 : 1 + Dice.Next(2);
        }
        for (var i = 0; i < _count; i++)
        {
            ref var p = ref _p[i];
            p.Phase += p.Spin * _k;
            p.Aux += (p.VX + MathF.Sin(p.Phase) * 0.028f) * _k;
            p.Y += (p.VY + MathF.Sin(p.Phase * 1.6f) * 0.22f) * _k;
            p.X += (MathF.Sin(p.Phase * 0.8f) * (sakura ? 0.8f : 0.6f) + _wind * 0.6f) * _k;
            if (p.Y > H + 10) { p.Y = -10; p.X = Roll(0, W); }
            p.X = Around(p.X, 10);
            var turn = MathF.Cos(p.Phase * 1.3f);                  // tumbling: partly edge-on and back
            var wide = 0.3f + 0.7f * MathF.Abs(turn);
            var face = turn > 0 ? p.Rgb : EffectRaster.Mix(p.Rgb, 0, 0.14f);
            var light = EffectRaster.Mix(face, 0xFFFFFF, sakura ? 0.3f : 0.16f);
            if (sakura)
            {
                Shape(Petal, p.X, p.Y, p.Aux, p.Size, p.Size * wide, light, 0.95f, face, 0.95f);
                Shape(PetalHeart, p.X, p.Y, p.Aux, p.Size, p.Size * wide, Ink(0xE86A98), 0.32f, Ink(0xE86A98), 0.32f);
                continue;
            }
            var maple = p.Kind == 2;
            Shape(maple ? Maple : Leaf, p.X, p.Y, p.Aux, p.Size * (maple ? 0.9f : wide), p.Size * (maple ? 0.9f * wide : 1), light, 0.96f, EffectRaster.Mix(face, 0, 0.1f), 0.96f);
            var (sin, cos) = MathF.SinCos(p.Aux);                  // the rib along the middle
            float stretch = p.Size * (maple ? 0.9f * wide : 1), from = -7 * stretch, to = 6 * stretch;
            var rib = EffectRaster.Mix(p.Rgb, 0x3A1400, 0.55f);
            _raster.Line(p.X - from * sin, p.Y + from * cos, p.X - to * sin, p.Y + to * cos, 0.4f, 0.9f, rib, 0.5f, rib, 0.7f);
        }
    }

    // ---- Embers: sparks rising from the bottom, glowing orange to red, swaying and fading as they climb.
    private static readonly uint[] EmberColours = [0xFFBE50, 0xFF8228, 0xFF5028];

    private void Embers()
    {
        for (var wanted = Room(1700, 14, 70); _count < wanted;)
        {
            ref var p = ref Spawn();
            (p.Size, p.X, p.Y, p.VY, p.Phase) = (Roll(1.4f, 4.2f), Roll(0, W), Roll(0, H), -Roll(0.4f, 1.3f), Turn());
            (p.Spin, p.Life, p.Rgb) = (Roll(0.05f, 0.13f), Roll(0.7f, 1), Ink(EmberColours[Dice.Next(3)]));
        }
        // The heat they come from.
        var heat = MathF.Min(H * 0.5f, 34);
        _raster.Box(0, H - heat, W, heat, Ink(0xFF6A20), 0, Ink(0xFF5A18), 0.2f + 0.05f * MathF.Sin(_time * 0.09f));
        var hot = _light ? 0xD83A00u : 0xFFF0C0u;
        for (var i = 0; i < _count; i++)
        {
            ref var p = ref _p[i];
            p.Phase += p.Spin * _k;
            var side = MathF.Sin(p.Phase) * 0.6f + MathF.Sin(p.Phase * 0.43f) * 0.35f;
            p.Y += p.VY * _k;
            p.X += side * _k;
            if (p.Y < -8) { p.Y = H + 4; p.X = Roll(0, W); }
            var climb = Math.Clamp(1 - p.Y / H, 0, 1);             // 0 at the bottom, 1 at the top
            var alpha = Math.Clamp((1 - climb * climb) * (0.72f + 0.28f * MathF.Sin(p.Phase * 3)) * p.Life + 0.05f, 0, 1);
            _raster.Glow(p.X, p.Y, p.Size * 2, p.Rgb, alpha * 0.75f);
            _raster.Line(p.X - side * 7, p.Y - p.VY * 8, p.X, p.Y, 0.3f, p.Size * 0.4f, p.Rgb, 0, EffectRaster.Mix(hot, p.Rgb, climb), alpha);
        }
    }

    // ---- Equalizer: slim bars that dance like music, each with a cap that falls slowly after a peak. A tall dock gets bars from its side.
    private void Equalizer()
    {
        var tall = H > W;
        float along = tall ? H : W, across = tall ? W : H;
        var bars = (int)Math.Clamp(along / 9, 4, 190);
        while (_count < bars)
        {
            ref var bar = ref Spawn();
            (bar.Phase, bar.Spin, bar.Aux) = (Turn(), Roll(0.07f, 0.17f), Roll(0.55f, 1));
        }
        uint low = Ink(0x9A6BFF), middle = Ink(0x4FA8FF), high = Ink(0x7CFFC9), cap = _light ? 0x14618Cu : 0xF0FFFAu;
        var beat = MathF.Pow(MathF.Max(0, MathF.Sin(_time * 0.17f)), 6);
        for (var i = 0; i < _count; i++)
        {
            ref var bar = ref _p[i];
            bar.Phase += bar.Spin * _k;
            var place = i / (float)bars;
            // Two waves and a slow swell make a pattern that does not repeat; the beat lifts the bass.
            var level = 0.44f + 0.24f * MathF.Sin(bar.Phase) + 0.17f * MathF.Sin(bar.Phase * 2.7f + i) + 0.2f * MathF.Sin(_time * 0.04f + place * 9) + beat * 0.3f * (0.5f + 0.5f * MathF.Cos(place * 19));
            level = Math.Clamp(level * bar.Aux, 0.05f, 0.92f);
            bar.Life += (level - bar.Life) * MathF.Min(1, 0.55f * _k);
            bar.Size = MathF.Max(bar.Life, bar.Size - 0.012f * _k);          // the cap
            var at = (i + 0.5f) * along / bars;
            var length = bar.Life * across;
            var tip = bar.Life > 0.5f ? EffectRaster.Mix(middle, high, bar.Life * 2 - 1) : EffectRaster.Mix(low, middle, bar.Life * 2);
            if (tall)
            {
                _raster.Line(2, at, MathF.Max(length, 3), at, 4.4f, 4.4f, low, 0.35f, tip, 0.88f);
                _raster.Box(bar.Size * across + 2, at - 2.2f, 1.6f, 4.4f, cap, 0.85f);
                continue;
            }
            _raster.Box(at - 2.2f, H - length, 4.4f, length, tip, 0.88f, low, 0.35f);
            _raster.Box(at - 1.4f, H - length - 0.8f, 2.8f, 0.8f, tip, 0.88f);                      // a rounder top
            _raster.Box(at - 2.2f, H - bar.Size * H - 3.6f, 4.4f, 1.5f, cap, 0.85f);
        }
    }

    // ---- Matrix: falling columns of green characters with a bright head and a fading trail.
    private const string MatrixGlyphs = "01アイウエオカキクケコサシスセソ<>=+*";
    private byte[][]? _letters;
    private int _letterWidth;

    private void Matrix()
    {
        const float Across = 11, Down = 12;
        if (_letters is null) CutLetters((int)(Across * _raster.Scale), (int)(Down * _raster.Scale));
        int columns = Math.Max(2, (int)(W / Across)), rows = (int)(H / Down) + 1, drops = columns * Math.Max(1, rows / 12);
        // Each cell keeps its letter; now and then one changes.
        var letters = Buffer(columns * rows);
        if (_count == 0)
        {
            for (var i = 0; i < letters.Length; i++) letters[i] = Dice.Next(MatrixGlyphs.Length);
            while (_count < drops)
            {
                ref var p = ref Spawn();
                (p.Layer, p.Y, p.VY, p.Life) = ((_count - 1) % columns, Roll(-rows * 0.5f, rows * 1.3f), Roll(0.09f, 0.3f), Dice.Next(5, 12));
            }
        }
        for (var i = columns * rows / 60 + 1; i > 0; i--) letters[Dice.Next(columns * rows)] = Dice.Next(MatrixGlyphs.Length);
        uint head = _light ? 0x003A14u : 0xDCFFE6u, body = Ink(0x3CDC6E), old = Ink(0x1E9A5A);
        var inset = (W - columns * Across) / 2;
        for (var i = 0; i < _count; i++)
        {
            ref var p = ref _p[i];
            p.Y += p.VY * _k;
            if (p.Y - p.Life > rows) (p.Y, p.VY, p.Life) = (-Roll(0, rows * 0.6f), Roll(0.09f, 0.3f), Dice.Next(5, 12));
            var first = (int)MathF.Floor(p.Y);
            var x = inset + p.Layer * Across;
            if (first >= 0 && first < rows) _raster.Glow(x + Across / 2, (first + 0.5f) * Down, 10, body, 0.4f);
            for (var back = 0; back <= p.Life; back++)
            {
                var row = first - back;
                if (row < 0 || row >= rows) continue;
                var fade = 1 - (p.Y - row) / (p.Life + 1);
                if (fade <= 0) continue;
                _raster.Stamp(_letters![(int)letters[p.Layer * rows + row]], _letterWidth, (int)(x * _raster.Scale), (int)(row * Down * _raster.Scale),
                    back == 0 ? head : EffectRaster.Mix(old, body, fade * 1.4f), back == 0 ? 1 : 0.95f * MathF.Pow(fade, 1.2f));
            }
        }
    }

    /// <summary>Draws the letters once; from then on they are only stamped.</summary>
    private void CutLetters(int width, int height)
    {
        _letterWidth = width;
        var face = new Typeface(new FontFamily("Consolas, Yu Gothic, MS Gothic, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var pixels = new byte[width * height * 4];
        _letters = [.. MatrixGlyphs.Select(letter =>
        {
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                var text = new FormattedText(letter.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, height * 0.86, Brushes.White, 1);
                context.DrawText(text, new Point((width - text.Width) / 2, (height - text.Height) / 2));
            }
            var picture = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            picture.Render(visual);
            picture.CopyPixels(pixels, width * 4, 0);
            var mask = new byte[width * height];
            for (var i = 0; i < mask.Length; i++) mask[i] = pixels[i * 4 + 3];
            return mask;
        })];
    }

    // ---- Waves: layered translucent swells along the bottom with bright crests, rolling at different speeds.
    private static readonly uint[] WaveColours = [0x3E8BFF, 0x35C6E6, 0x7C9CFF];

    private void Waves()
    {
        var tops = Buffer(_raster.Width);
        var swell = MathF.Min(H, 110);
        var crest = _light ? 0x2D6FD0u : 0xE4FAFFu;
        for (var layer = 0; layer < 3; layer++)
        {
            var phase = _time * (0.035f + layer * 0.02f) + layer * 2.1f;
            float height = swell * (0.15f - layer * 0.028f), level = H - swell * (0.5f - layer * 0.14f), length = 0.021f + layer * 0.006f;
            for (var px = 0; px < _raster.Width; px++)
            {
                var x = px / _raster.Scale;
                var y = level + (MathF.Sin(x * length + phase) + 0.35f * MathF.Sin(x * length * 2.3f - phase * 1.4f) + 0.3f * MathF.Sin(x * length * 0.41f + phase * 0.6f)) * height;
                tops[px] = y * _raster.Scale;
            }
            _raster.Below(tops.AsSpan(0, _raster.Width), Ink(WaveColours[layer]), 0.36f, 0.2f, crest, 0.42f);
        }
    }

    // ---- Sparkles: four-point glints that flash and fade in place, like glitter.
    private static readonly Vector2[] Glint = Outline("M0,-8 C0.6,-1.8 1.8,-0.6 8,0 C1.8,0.6 0.6,1.8 0,8 C-0.6,1.8 -1.8,0.6 -8,0 C-1.8,-0.6 -0.6,-1.8 0,-8 Z");
    private static readonly uint[] GlintColours = [0xFFFFFF, 0xFFF0BE, 0xC8E6FF, 0xFFD6F2];

    private void Sparkles()
    {
        for (var wanted = Room(1900, 10, 64); _count < wanted;)
        {
            ref var p = ref Spawn();
            (p.X, p.Y, p.Phase, p.Spin, p.Aux, p.Rgb) = (Roll(0, W), Roll(0, H), Turn(), Roll(0.05f, 0.13f), Roll(0.45f, 1.35f), Ink(GlintColours[Dice.Next(4)]));
        }
        for (var i = 0; i < _count; i++)
        {
            ref var p = ref _p[i];
            p.Phase += p.Spin * _k;
            if (p.Phase > MathF.Tau) { p.Phase -= MathF.Tau; p.X = Roll(0, W); p.Y = Roll(2, H - 2); }
            var flash = MathF.Pow(MathF.Max(0, MathF.Sin(p.Phase)), 4);        // mostly dark, a short bright flash
            _raster.Glow(p.X, p.Y, 1.6f, p.Rgb, 0.3f);                         // a speck of glitter stays between two flashes
            if (flash < 0.02f) continue;
            var size = p.Aux * (0.25f + 0.85f * flash);
            _raster.Glow(p.X, p.Y, 8 * size, p.Rgb, flash * 0.4f);
            Shape(Glint, p.X, p.Y, flash * 0.35f, size, size, p.Rgb, flash, p.Rgb, flash);
        }
    }

    // ---- Mist: slow banks of fog that drift past each other and thicken and thin.
    private void Mist()
    {
        uint near = Ink(0xE6EEFB), far = Ink(0xBFD2EE);
        var t = _time * 0.01f;
        var small = Small(0.25f);
        for (var py = 0; py < small.Height; py++)
        {
            var y = (py + 0.5f) / small.Scale;
            var low = H > 120 ? 1 : 0.62f + 0.5f * y / H;                                            // thicker near the ground
            var row = small.Pixels.AsSpan(py * small.Width, small.Width);
            for (var px = 0; px < row.Length; px++)
            {
                var x = px / small.Scale;
                var wisp = EffectRaster.Noise(x * 0.0085f - t * 1.1f, y * 0.021f, t * 0.6f) * 0.62f + EffectRaster.Noise(x * 0.024f - t * 2, y * 0.05f + t * 0.4f, t + 9) * 0.38f;
                var bank = EffectRaster.Noise(x * 0.006f + t * 0.8f + 40, y * 0.017f + 7, t * 0.5f + 5) * 0.66f + EffectRaster.Noise(x * 0.019f + t * 1.6f, y * 0.043f, t * 0.9f + 30) * 0.34f;
                float a = Math.Clamp((bank - 0.36f) * 2.4f, 0, 1) * 0.42f * low, b = Math.Clamp((wisp - 0.4f) * 2.6f, 0, 1) * 0.62f * low;
                row[px] = EffectRaster.Pack(far, a);
                EffectRaster.Over(ref row[px], EffectRaster.Pack(near, b));
            }
        }
        _raster.Stretch(small);
    }

    // ---- Lanterns: warm paper lanterns that glow and float slowly upward.
    private static readonly Vector2[] LanternBody = Outline("M-4.2,6.4 C-5.4,2.5 -6,-2 -5.4,-4.6 C-4.8,-7 -2.6,-7.8 0,-7.8 C2.6,-7.8 4.8,-7 5.4,-4.6 C6,-2 5.4,2.5 4.2,6.4 Z");
    private static readonly Vector2[] LanternFlame = Outline("M-3.6,6 C-3.4,2 -2,-1.5 0,-2.6 C2,-1.5 3.4,2 3.6,6 Z");

    private void Lanterns()
    {
        for (var wanted = Room(6200, 5, 26); _count < wanted;)
        {
            ref var p = ref Spawn();
            (p.Size, p.X, p.Y, p.Phase, p.Spin) = (Roll(0.65f, 1.5f), Roll(0, W), Roll(0, H), Turn(), Roll(0.02f, 0.045f));
            p.VY = -(0.12f + p.Size * 0.16f + Roll(0, 0.12f));
        }
        for (var i = 0; i < _count; i++)
        {
            ref var p = ref _p[i];
            p.Phase += p.Spin * _k;
            p.Y += p.VY * _k;
            p.X += MathF.Sin(p.Phase) * 0.32f * _k;
            if (p.Y < -14 * p.Size) { p.Y = H + 12 * p.Size; p.X = Roll(0, W); }
            var flicker = 0.86f + 0.09f * MathF.Sin(p.Phase * 9) + 0.05f * MathF.Sin(p.Phase * 23);
            var turn = MathF.Sin(p.Phase * 1.3f) * 0.13f;
            _raster.Glow(p.X, p.Y, 19 * p.Size, Ink(0xFFB050), 0.5f * flicker);
            Shape(LanternBody, p.X, p.Y, turn, p.Size, p.Size, 0xE9682E, 0.94f, 0xFFC765, 0.97f);
            Shape(LanternFlame, p.X, p.Y, turn, p.Size, p.Size, 0xFFE08A, 0.25f * flicker, 0xFFF9DC, 0.95f * flicker);
            float w = 4.2f * p.Size, y = p.Y + 6.4f * p.Size;
            _raster.Line(p.X - w, y - turn * w, p.X + w, y + turn * w, 1.1f, 1.1f, 0x8A3412, 0.9f, 0x8A3412, 0.9f);   // the ring at the opening
        }
    }
}
