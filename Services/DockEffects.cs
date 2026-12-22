using System.Diagnostics;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Dockhaven.Services;

/// <summary>
/// The soft moving backgrounds of the dock (30 kinds). They never take clicks, and an effect that is off holds nothing: no element, no timer,
/// no picture.
/// </summary>
public sealed class EffectsLayer : Grid
{
    internal static readonly string[] Kinds = ["snow", "fireworks", "rays", "rain", "confetti", "fireflies", "stars", "bubbles", "comets",
        "aurora", "sakura", "leaves", "embers", "equalizer", "matrix", "waves", "sparkles", "mist", "lanterns",
        "lava", "constellations", "koi", "jellyfish", "ink", "neon", "dandelions", "fire", "soap", "city", "planes"];
    private DockParticleEffect? _effect;
    private string _kind = "off";

    public EffectsLayer() => IsHitTestVisible = false;

    /// <summary>The dock behind this layer stays dark in the light theme too (the compact dock).</summary>
    internal bool AlwaysDark { get; init; }

    internal static IEnumerable<string> ReadKinds(string? value) =>
        (value ?? "").Split(',').Select(kind => kind.Trim()).Where(kind => Kinds.Contains(kind)).Take(1);

    internal static string SaveKinds(IEnumerable<string> kinds) => kinds.FirstOrDefault(Kinds.Contains) ?? "off";

    public void SetKind(string? value, bool allowed)
    {
        var kind = allowed ? SaveKinds(ReadKinds(value)) : "off";
        if (kind == _kind) return;
        _kind = kind;
        _effect?.Stop();
        Children.Clear();
        _effect = kind == "off" ? null : new DockParticleEffect(kind, AlwaysDark);
        if (_effect is not null) Children.Add(_effect);
    }
}

/// <summary>
/// One running effect. Every frame is drawn in memory (<see cref="EffectRaster"/>) and shown as one picture: no shape elements, no layout and
/// no garbage. This file holds the engine and the first nine effects.
/// </summary>
internal sealed partial class DockParticleEffect : FrameworkElement
{
    /// <summary>One moving thing. What the fields mean is up to each effect.</summary>
    private struct Particle
    {
        public float X, Y, VX, VY, Life, Phase, Spin, Aux, Size;
        public int Layer, Kind;
        public uint Rgb;
    }

    private const double TicksPerSecond = 22;                      // speeds are written per tick of the first version's timer
    private const float CornerRadius = 17;                         // the dock's own rounding
    internal const float LongRun = 500_000;                        // ticks (about 6 hours)
    private static readonly Random Dice = new();
    private static readonly uint[] Party = [0xFF5F57, 0xFFBD2E, 0x28C840, 0x0A84FF, 0xBF5AF2, 0xFF375F];

    private readonly DispatcherTimer _timer;
    private readonly Action _draw;
    private readonly double _sharpness;
    private readonly bool _alwaysDark;
    private readonly EffectRaster _raster = new();
    private EffectRaster? _small;                                  // the cloud-like effects work here first
    private readonly Stopwatch _clock = new();
    private WriteableBitmap? _picture;
    private Particle[] _p = new Particle[128];
    private int _count;
    private float W, H, _misfit;                                   // the size the effect lives in (DIPs); how long the dock has had another one
    private float _next;                                           // ticks until the next rocket, comet, drop
    private float _k, _time;                                       // ticks since the last frame, ticks since the start
    private bool _light;

    internal DockParticleEffect(string kind, bool alwaysDark = false)
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        FlowDirection = FlowDirection.LeftToRight;                 // letters are never mirrored
        _alwaysDark = alwaysDark;
        // What draws it, how many pixels per DIP it needs at most (soft things need fewer than sharp ones), time between frames.
        (_draw, _sharpness, var pause) = kind switch
        {
            "snow" => ((Action)Snow, 1.5, Calm),
            "rain" => (Rain, 1.5, Lively),
            "confetti" => (Confetti, 1.5, Lively),
            "fireflies" => (Fireflies, 1, Calm),
            "stars" => (Stars, 1.5, Calm),
            "fireworks" => (Fireworks, 1.5, Lively),
            "rays" => (Rays, 1, Calm),
            "bubbles" => (Bubbles, 1.5, Calm),
            "comets" => (Comets, 1.5, Lively),
            "aurora" => (Aurora, 1, Calm),
            "sakura" => (Sakura, 1.5, Lively),
            "leaves" => (Leaves, 1.5, Lively),
            "embers" => (Embers, 1.5, Lively),
            "equalizer" => (Equalizer, 1.5, Lively),
            "matrix" => (Matrix, 2, Calm),
            "waves" => (Waves, 1, Calm),
            "sparkles" => (Sparkles, 1.5, Calm),
            "mist" => (Mist, 1, Calm),
            "lanterns" => (Lanterns, 1.5, Calm),
            "lava" => (Lava, 1, Calm),
            "constellations" => (Constellations, 1.5, Calm),
            "koi" => (Koi, 1.5, Lively),
            "jellyfish" => (Jellyfish, 1.5, Lively),
            "ink" => (InkInWater, 1, Calm),
            "neon" => (Neon, 1.5, Lively),
            "dandelions" => (Dandelions, 1.5, Calm),
            "fire" => (Fire, 1, Lively),
            "soap" => (Soap, 1, Calm),
            "city" => (City, 1.5, Calm),
            "planes" => (Planes, 1.5, Lively),
            _ => (Nothing, 1, Calm)
        };
        _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(pause) };
        _timer.Tick += (_, _) => { var ms = _clock.Elapsed.TotalMilliseconds; _clock.Restart(); Step(ms); };
        IsVisibleChanged += (_, _) => { if (IsVisible) { _clock.Restart(); _timer.Start(); } else _timer.Stop(); };
    }

    private const int Lively = 40, Calm = 55;                      // ms between frames

    private static void Nothing() { }

    internal void Stop() => _timer.Stop();

    /// <summary>The last frame, for the tests.</summary>
    internal BitmapSource? Picture => _picture;
    internal EffectRaster Raster => _raster;
    internal int Things => _count;
    internal float Time => _time;

    protected override void OnRender(DrawingContext context)
    {
        if (_picture is not null) context.DrawImage(_picture, new Rect(RenderSize));
    }

    /// <summary>Moves everything on by the time that passed and shows the new frame.</summary>
    internal void Step(double milliseconds = 1000 / TicksPerSecond)
    {
        if (ActualWidth < 20 || ActualHeight < 16) return;          // no dock is that small, and some effects need the room
        _k = (float)Math.Clamp(milliseconds * TicksPerSecond / 1000, 0.1, 3);
        _time += _k;
        if (_time > LongRun) (_time, W) = (0, 0);                   // a float stops counting after some days: start again
        FitDock();
        _raster.Clear();
        _draw();
        _raster.RoundCorners(CornerRadius);
        if (_picture is null || _picture.PixelWidth != _raster.Width || _picture.PixelHeight != _raster.Height)
        {
            _picture = new WriteableBitmap(_raster.Width, _raster.Height, 96, 96, PixelFormats.Pbgra32, null);
            InvalidateVisual();
        }
        _picture.WritePixels(new Int32Rect(0, 0, _raster.Width, _raster.Height), _raster.Pixels, _raster.Width * 4, 0);
    }

    /// <summary>
    /// The effect lives in the size the dock had when it started. A dock that grows a little (one more app) or changes its length under the pointer
    /// (magnifying) only stretches the picture, so nothing jumps; when it stays clearly bigger or smaller for a second, the effect starts again.
    /// </summary>
    private void FitDock()
    {
        var scale = (float)Math.Min(_sharpness, VisualTreeHelper.GetDpi(this).DpiScaleX);
        var light = !_alwaysDark && ThemeManager.CurrentTheme == Models.AppTheme.Light;
        var fits = SameDock(ActualWidth / W, ActualHeight / H, Window.GetWindow(this)?.IsMouseOver == true);
        _misfit = fits ? 0 : _misfit + _k;
        if (W > 0 && _misfit < TicksPerSecond && scale == _raster.Scale && light == _light) return;
        (W, H, _light, _misfit) = ((float)ActualWidth, (float)ActualHeight, light, 0);
        _raster.Resize((int)MathF.Ceiling(W * scale), (int)MathF.Ceiling(H * scale), scale);
        Restart();
    }

    /// <summary>Whether the running effect can stay, given how much wider and taller the dock is now. Magnifying changes one of the two only.</summary>
    internal static bool SameDock(double wider, double taller, bool pointerOn)
    {
        bool width = Math.Abs(wider - 1) < 0.12, height = Math.Abs(taller - 1) < 0.12;
        return pointerOn ? width || height : width && height;
    }

    /// <summary>Forgets every particle, table and stored picture.</summary>
    private void Restart()
    {
        _count = 0;
        _next = 0;
        _cells = null;
        _back = null;
        _letters = null;
    }

    // ---- Helpers the effects share
    private static float Roll() => Dice.NextSingle();
    private static float Roll(float from, float to) => from + Dice.NextSingle() * (to - from);
    private static float Turn() => Dice.NextSingle() * MathF.Tau;

    /// <summary>How many things fit: one per so many square DIPs, within limits.</summary>
    private int Room(float areaEach, int least, int most) => (int)Math.Clamp(W * H / areaEach, least, most);

    private ref Particle Spawn()
    {
        if (_count == _p.Length) Array.Resize(ref _p, _count * 2);
        _p[_count] = default;
        return ref _p[_count++];
    }

    /// <summary>What leaves at one side comes back at the other.</summary>
    private float Around(float x, float margin) => x < -margin ? W + margin : x > W + margin ? -margin : x;

    private void Remove(int index) => _p[index] = _p[--_count];

    /// <summary>
    /// The colour to draw with. On a light dock a white flake or a yellow spark cannot be seen, so there a bright colour is made deeper (and a
    /// colourless one a cool slate); on a dark dock it stays as it is.
    /// </summary>
    private uint Ink(uint rgb)
    {
        if (!_light) return rgb;
        float r = rgb >> 16, g = rgb >> 8 & 255, b = rgb & 255;
        if (0.3f * r + 0.59f * g + 0.11f * b < 130) return rgb;
        var grey = 1 - (MathF.Max(r, MathF.Max(g, b)) - MathF.Min(r, MathF.Min(g, b))) / 42;
        if (grey > 0) { r += (92 - r) * grey * 0.8f; g += (138 - g) * grey * 0.8f; b += (222 - b) * grey * 0.8f; }
        var middle = 0.3f * r + 0.59f * g + 0.11f * b;
        var down = MathF.Min(1, 142 / middle);
        float Deep(float c) => Math.Clamp((middle + (c - middle) * 1.9f) * down, 0, 255);
        return (uint)Deep(r) << 16 | (uint)Deep(g) << 8 | (uint)Deep(b);
    }

    /// <summary>The small picture for a cloud-like effect, so many pixels per DIP, empty.</summary>
    private EffectRaster Small(float scale)
    {
        _small ??= new();
        _small.Resize((int)MathF.Ceiling(W * scale), (int)MathF.Ceiling(H * scale), scale);
        _small.Clear();
        return _small;
    }

    private float _wind;

    /// <summary>A gentle wind that changes slowly (-1 to 1): flakes, confetti and leaves lean with it.</summary>
    private void Wind() => _wind = MathF.Sin(_time * 0.018f) * 0.6f + MathF.Sin(_time * 0.0067f + 1.3f) * 0.4f;

    /// <summary>Fills a shape given around (0,0): stretched, turned and moved to its place.</summary>
    private void Shape(ReadOnlySpan<Vector2> shape, float x, float y, float angle, float sizeX, float sizeY, uint top, float topAlpha, uint bottom, float bottomAlpha)
    {
        Span<Vector2> placed = stackalloc Vector2[shape.Length];
        var (sin, cos) = MathF.SinCos(angle);
        for (var i = 0; i < shape.Length; i++)
        {
            float px = shape[i].X * sizeX, py = shape[i].Y * sizeY;
            placed[i] = new(x + px * cos - py * sin, y + px * sin + py * cos);
        }
        _raster.Fill(placed, top, topAlpha, bottom, bottomAlpha);
    }

    /// <summary>A curved outline as points, once, for <see cref="Shape"/>.</summary>
    private static Vector2[] Outline(string path)
    {
        var flat = Geometry.Parse(path).GetFlattenedPathGeometry(0.12, ToleranceType.Absolute).Figures[0];
        return [new((float)flat.StartPoint.X, (float)flat.StartPoint.Y), .. flat.Segments.SelectMany(segment => segment switch
        {
            PolyLineSegment many => many.Points.AsEnumerable(),
            LineSegment one => [one.Point],
            _ => []
        }).Select(point => new Vector2((float)point.X, (float)point.Y))];
    }

    // ---- Rain: slanted, tapered streaks in three depth layers, with ripples and tiny droplets where they land.
    private const float RainSlant = 0.2126f;                       // 12 degrees from upright: a light wind
    private static readonly float[] RainAlpha = [0.30f, 0.50f, 0.78f];

    private void Rain()
    {
        var wanted = Room(850, 24, 90);
        var streaks = 0;
        for (var i = 0; i < _count; i++) if (_p[i].Kind == 0) streaks++;
        for (; streaks < wanted; streaks++)
        {
            ref var drop = ref Spawn();
            drop.Layer = Dice.Next(3);                             // 0 far, 1 middle, 2 near
            drop.Size = 10 + drop.Layer * 8 + Roll(0, 8);          // length
            drop.X = Roll(0, W + H * RainSlant);
            drop.Y = Roll(-20, H);
            drop.VY = 5.5f + drop.Layer * 3.2f + Roll(0, 2);       // nearer drops fall faster
            drop.Life = H * (drop.Layer == 0 ? Roll(0.55f, 0.8f) : Roll(0.78f, 0.98f)); // where it lands: farther drops land higher
        }
        uint tail = Ink(0xAAD2FF), head = Ink(0xD2EAFF), water = Ink(0xC8E6FF);
        for (var i = _count - 1; i >= 0; i--)
        {
            ref var p = ref _p[i];
            if (p.Kind == 0)
            {
                p.Y += p.VY * _k;
                p.X -= p.VY * RainSlant * _k;
                if (p.Y >= p.Life)
                {
                    float x = p.X + (p.Y - p.Life) * RainSlant, y = p.Life;
                    var layer = p.Layer;
                    p.Y = -Roll(0, 30);
                    p.X = Roll(0, W + H * RainSlant);
                    if (layer > 0 && _count < 160) Splash(x, y, layer);
                    continue;
                }
                _raster.Line(p.X + p.Size * RainSlant, p.Y - p.Size, p.X, p.Y, 0.6f, 0.9f + p.Layer * 0.55f, tail, 0, head, RainAlpha[p.Layer]);
            }
            else if (p.Kind == 1)                                  // ripple, seen from the side
            {
                p.Life -= 0.07f * _k;
                if (p.Life <= 0) { Remove(i); continue; }
                _raster.Disc(p.X, p.Y, 1.5f + (1 - p.Life) * p.Size, water, MathF.Min(1, p.Life * 1.4f) * 0.6f, flat: 0.3f, rim: 0.9f);
            }
            else                                                   // droplet thrown up
            {
                p.Life -= 0.06f * _k;
                if (p.Life <= 0) { Remove(i); continue; }
                p.X += p.VX * _k;
                p.Y += p.VY * _k;
                p.VY += 0.28f * _k;
                _raster.Disc(p.X, p.Y, 0.85f, water, MathF.Min(1, p.Life * 1.4f) * 0.85f);
            }
        }
    }

    private void Splash(float x, float y, int layer)
    {
        ref var ring = ref Spawn();
        (ring.Kind, ring.X, ring.Y, ring.Life, ring.Size) = (1, x, y, 1, 5 + layer * 3);
        for (var d = 0; d < 2 + layer; d++)
        {
            ref var droplet = ref Spawn();
            (droplet.Kind, droplet.X, droplet.Y, droplet.Life) = (2, x, y, 1);
            droplet.VX = (Roll() - 0.5f) * (1.4f + layer * 0.5f);
            droplet.VY = -(1 + Roll() * (1.2f + layer * 0.5f));
        }
    }

    // ---- Snow: soft flakes in three depths, blown about by a changing wind, melting away near the bottom.
    private static readonly float[] SnowAlpha = [0.55f, 0.8f, 1];

    private void Snow()
    {
        Wind();
        for (var wanted = Room(1000, 22, 80); _count < wanted;)
        {
            ref var flake = ref Spawn();
            flake.Layer = Dice.Next(3);
            flake.Size = 1.9f + flake.Layer * 1.35f + Roll();
            flake.X = Roll(0, W);
            flake.Y = Roll(-8, H);
            flake.VY = 0.35f + flake.Layer * 0.3f + Roll() * 0.25f;
            flake.Phase = Turn();
            flake.Spin = Roll(0.02f, 0.06f);                       // how fast it sways
        }
        uint white = _light ? 0x86A6DCu : 0xF4F9FFu;
        for (var i = 0; i < _count; i++)
        {
            ref var p = ref _p[i];
            p.Phase += p.Spin * _k;
            p.Y += p.VY * _k;
            p.X += (MathF.Sin(p.Phase) * (0.35f + p.Layer * 0.15f) + _wind * (0.25f + p.Layer * 0.3f)) * _k;
            var melt = Math.Clamp((H * 1.02f - p.Y) / 13, 0, 1);
            if (melt <= 0) { p.Y = -6 - Roll() * 14; p.X = Roll(0, W); }
            p.X = Around(p.X, 6);
            _raster.Glow(p.X, p.Y, p.Size, white, SnowAlpha[p.Layer] * melt);
            if (p.Layer == 2) _raster.Disc(p.X, p.Y, p.Size * 0.42f, white, 0.75f * melt);
        }
    }

    // ---- Confetti: paper pieces that tumble (they turn edge-on and flat again), flutter and slow to a drift.
    private static readonly Vector2[] Paper = [new(-1, -1), new(1, -1), new(1, 1), new(-1, 1)];

    private void Confetti()
    {
        Wind();
        for (var wanted = Room(1800, 14, 60); _count < wanted;)
        {
            ref var piece = ref Spawn();
            piece.Rgb = Ink(Party[Dice.Next(Party.Length)]);
            (piece.Size, piece.Life) = (Roll(2, 4), Roll(3.5f, 6));  // half width, half height
            piece.X = Roll(0, W);
            piece.Y = Roll(-H * 0.3f, H);
            piece.VY = Roll(0.9f, 1.6f);
            piece.Phase = Turn();                                  // flip angle
            piece.Spin = Roll(0.12f, 0.32f);                       // flip speed
            piece.Aux = Turn();                                    // rotation in the plane
            piece.VX = Roll(-0.035f, 0.035f);
        }
        for (var i = 0; i < _count; i++)
        {
            ref var p = ref _p[i];
            p.Phase += p.Spin * _k;
            p.Aux += p.VX * _k;
            p.Y += (p.VY + MathF.Sin(p.Phase * 0.5f) * 0.25f) * _k;
            p.X += (MathF.Sin(p.Phase * 0.7f) * 0.9f + _wind * 0.5f) * _k;
            if (p.Y > H + 8) { p.Y = -8; p.X = Roll(0, W); }
            p.X = Around(p.X, 8);
            var flip = MathF.Cos(p.Phase);
            var shine = flip * flip * flip * flip * 0.45f;         // the face catches the light when it is flat
            var rgb = flip < 0 ? EffectRaster.Mix(p.Rgb, 0, 0.28f) : EffectRaster.Mix(p.Rgb, 0xFFFFFF, shine);
            Shape(Paper, p.X, p.Y, p.Aux, p.Size * MathF.Max(0.14f, MathF.Abs(flip)), p.Life, rgb, 0.95f, EffectRaster.Mix(rgb, 0, 0.12f), 0.95f);
        }
    }

    // ---- Light rays: soft shafts that drift and breathe, with dust drifting up through them.
    private void Rays()
    {
        const float Lean = 0.445f;                                 // 24 degrees
        var shafts = (int)Math.Clamp(W / 190, 2, 9);
        while (_count < shafts)
        {
            ref var shaft = ref Spawn();
            shaft.Phase = _count * 1.7f;
            shaft.Spin = Roll(0.006f, 0.014f);
            shaft.Aux = (_count - 0.6f) / shafts;                  // where it rests across the width
        }
        for (var wanted = shafts + Room(3400, 12, 36); _count < wanted;)
        {
            ref var dust = ref Spawn();
            (dust.Kind, dust.X, dust.Y, dust.VY, dust.Phase) = (1, Roll(0, W), Roll(0, H), -Roll(0.08f, 0.26f), Turn());
        }
        // The light along one line, then every row shows it shifted by the lean.
        var extra = (int)(H * Lean * _raster.Scale) + 2;
        var line = Buffer(_raster.Width + extra);
        Array.Clear(line);
        for (var i = 0; i < _count && _p[i].Kind == 0; i++)
        {
            ref var p = ref _p[i];
            p.Phase += p.Spin * _k;
            var wide = MathF.Max(12, MathF.Min(W / shafts, 200) * (0.36f + 0.13f * MathF.Sin(p.Phase * 1.3f))) * _raster.Scale;
            var middle = ((p.Aux + 0.08f * MathF.Sin(p.Phase)) * W + H * Lean * 0.5f) * _raster.Scale;
            var strength = 0.34f + 0.26f * MathF.Sin(p.Phase * 2.1f + 1);
            for (int x = Math.Max(0, (int)(middle - wide)), end = Math.Min(line.Length - 1, (int)(middle + wide)); x <= end; x++)
            {
                var d = (x - middle) / wide;
                // A soft shaft with a few finer beams inside.
                line[x] += strength * (1 - d * d) * (1 - d * d) * (0.8f + 0.2f * MathF.Sin(d * 9 + p.Phase * 3));
            }
        }
        uint top = _light ? 0xFFB938u : 0xFFF6DAu, low = _light ? 0x6FB2FFu : 0xBFE0FFu;
        for (var y = 0; y < _raster.Height; y++)
        {
            var t = y / (float)_raster.Height;
            var rgb = EffectRaster.Mix(top, low, t);
            var row = _raster.Pixels.AsSpan(y * _raster.Width, _raster.Width);
            var shift = (int)(y * Lean);
            for (var x = 0; x < row.Length; x++)
                if (line[x + shift] is > 0.01f and var light) row[x] = EffectRaster.Pack(rgb, MathF.Min(light, 0.8f) * (1 - 0.55f * t));
        }
        var speck = Ink(0xFFFAE1);
        for (var i = 0; i < _count; i++)
        {
            ref var p = ref _p[i];
            if (p.Kind == 0) continue;
            p.Phase += 0.05f * _k;
            p.Y += p.VY * _k;
            p.X += MathF.Sin(p.Phase) * 0.18f * _k;
            if (p.Y < -4) { p.Y = H + 2; p.X = Roll(0, W); }
            var glint = 0.5f + 0.5f * MathF.Sin(p.Phase * 1.6f);
            _raster.Glow(p.X, p.Y, 2.2f, speck, 0.25f + 0.75f * glint * glint);
        }
    }

    // ---- Fireflies: each wanders smoothly, glows with a soft halo and blinks on its own rhythm.
    private void Fireflies()
    {
        for (var wanted = Room(4200, 8, 32); _count < wanted;)
        {
            ref var fly = ref Spawn();
            (fly.Size, fly.X, fly.Y, fly.Phase, fly.Spin, fly.Aux) = (Roll(8, 15), Roll(0, W), Roll(0, H), Turn(), Roll(0.03f, 0.08f), Roll(0, 100));
        }
        uint glow = Ink(0xD6FF6E), heart = _light ? 0x6E8F00u : 0xFBFFD8u;
        for (var i = 0; i < _count; i++)
        {
            ref var p = ref _p[i];
            p.Aux += 0.02f * _k;
            p.Phase += p.Spin * _k;
            // Two slow waves of different speed make a path that never repeats exactly.
            p.X += (MathF.Sin(p.Aux * 1.3f) * 0.45f + MathF.Sin(p.Aux * 0.41f + 2) * 0.35f) * _k;
            p.Y += (MathF.Cos(p.Aux * 1.1f) * 0.3f + MathF.Sin(p.Aux * 0.53f) * 0.2f) * _k;
            if (p.X < -10) p.X = W + 8; else if (p.X > W + 10) p.X = -8;
            p.Y = Math.Clamp(p.Y, 4, H - 4);
            var blink = MathF.Pow(MathF.Max(0, MathF.Sin(p.Phase)), 3);      // mostly dark, then a bright pulse
            _raster.Glow(p.X, p.Y, p.Size, glow, 0.08f + 0.62f * blink);
            _raster.Glow(p.X, p.Y, 2.6f, heart, 0.35f + 0.65f * blink);
        }
    }

    // ---- Stars: twinkling points of different brightness, a faint drift, and now and then a shooting star.
    private static readonly uint[] StarColours = [0xFFFFFF, 0xFFFFFF, 0xCFE0FF, 0xFFE9C8];

    private void Stars()
    {
        for (var wanted = Room(1500, 16, 90); _count < wanted;)
        {
            ref var star = ref Spawn();
            star.Size = 1.1f + Roll() * Roll() * 3.4f;
            (star.X, star.Y, star.Phase, star.Spin) = (Roll(0, W), Roll(0, H), Turn(), Roll(0.03f, 0.12f));
            star.Rgb = Ink(StarColours[Dice.Next(StarColours.Length)]);
            star.VX = 0.02f + star.Size * 0.02f;                   // nearer (bigger) stars drift a little faster
        }
        _next -= _k;
        if (_next <= 0)
        {
            _next = Roll(110, 300);
            ref var streak = ref Spawn();
            (streak.Kind, streak.X, streak.Y, streak.Life) = (1, W * Roll(0.3f, 1), -4, 1);
            (streak.VX, streak.VY) = W > H ? (-Roll(6, 9), Roll(1.6f, 2.6f)) : (-Roll(1, 2), Roll(6, 9));
        }
        for (var i = _count - 1; i >= 0; i--)
        {
            ref var p = ref _p[i];
            if (p.Kind == 1)
            {
                p.X += p.VX * _k; p.Y += p.VY * _k; p.Life -= 0.03f * _k;
                if (p.Life <= 0) { Remove(i); continue; }
                var rgb = Ink(0xFFFFFF);
                _raster.Line(p.X - p.VX * 6, p.Y - p.VY * 6, p.X, p.Y, 0.4f, 1.7f, Ink(0x9CC4FF), 0, rgb, MathF.Min(1, p.Life * 2));
                _raster.Glow(p.X, p.Y, 4.5f, rgb, MathF.Min(1, p.Life * 2), core: true);
                continue;
            }
            p.Phase += p.Spin * _k;
            p.X -= p.VX * _k;
            if (p.X < -6) p.X = W + 4;
            var shimmer = Math.Clamp(0.5f + 0.5f * MathF.Sin(p.Phase) * MathF.Sin(p.Phase * 2.7f + 1), 0, 1);   // uneven, like real scintillation
            _raster.Glow(p.X, p.Y, p.Size * 1.9f, p.Rgb, 0.25f + 0.75f * shimmer, core: true);
            _raster.Disc(p.X, p.Y, p.Size * 0.36f, p.Rgb, 0.3f + 0.7f * shimmer);
            if (p.Size > 2.6f && shimmer > 0.45f)                  // the brightest ones flare into a small cross
            {
                float reach = p.Size * 2.4f * shimmer, flare = (shimmer - 0.45f) * 1.1f;
                _raster.Line(p.X, p.Y, p.X - reach, p.Y, 0.8f, 0.3f, p.Rgb, flare, p.Rgb, 0);
                _raster.Line(p.X, p.Y, p.X + reach, p.Y, 0.8f, 0.3f, p.Rgb, flare, p.Rgb, 0);
                _raster.Line(p.X, p.Y, p.X, p.Y - reach, 0.8f, 0.3f, p.Rgb, flare, p.Rgb, 0);
                _raster.Line(p.X, p.Y, p.X, p.Y + reach, 0.8f, 0.3f, p.Rgb, flare, p.Rgb, 0);
            }
        }
    }

    // ---- Fireworks: a rocket climbs with a trail, bursts into streaking sparks that slow in the air, fall and fade.
    private void Fireworks()
    {
        var power = Math.Clamp(MathF.Min(W, H) / 72, 0.7f, 1.3f);
        _next -= _k;
        if (_next <= 0 && _count < 320)
        {
            _next = Roll(30, 58) / Math.Clamp(MathF.Max(W, H) / 380, 1, 3.6f);
            ref var rocket = ref Spawn();
            rocket.X = W * Roll(0.08f, 0.92f);
            rocket.Life = H > W ? H * Roll(0.05f, 0.85f) : H * Roll(0.2f, 0.5f);        // bursts when it climbs above this height
            rocket.Y = MathF.Min(H + 4, rocket.Life + 90);
            rocket.VX = Roll(-0.3f, 0.3f);
            rocket.VY = -Roll(3.4f, 4.8f);
            rocket.Rgb = Ink(Party[Dice.Next(Party.Length)]);
        }
        var hot = _light ? 0xFF8A00u : 0xFFFAEBu;
        for (var i = _count - 1; i >= 0; i--)
        {
            ref var p = ref _p[i];
            if (p.Kind == 0)                                       // rocket
            {
                p.X += p.VX * _k; p.Y += p.VY * _k; p.VY += 0.012f * _k;
                if (p.Y <= p.Life)
                {
                    var (x, y, rgb) = (p.X, p.Y, p.Rgb);
                    Remove(i);
                    Burst(x, y, rgb, power);
                    continue;
                }
                _raster.Line(p.X - p.VX * 5, p.Y - p.VY * 5, p.X, p.Y, 0.6f, 1.9f, p.Rgb, 0, hot, 0.95f);
            }
            else if (p.Kind == 1)                                  // spark
            {
                var slow = MathF.Pow(0.955f, _k);                  // the air slows it, gravity pulls it down
                p.VX *= slow; p.VY = p.VY * slow + 0.045f * _k;
                p.X += p.VX * _k; p.Y += p.VY * _k;
                p.Life -= (0.017f + p.Spin) * _k;
                if (p.Life <= 0 || p.Y > H + 8) { Remove(i); continue; }
                p.Phase += 0.9f * _k;
                var bright = MathF.Min(1, p.Life * 1.6f) * (0.75f + 0.25f * MathF.Sin(p.Phase));   // glitter
                var streak = 3.2f + (1 - p.Life) * 5;               // slower sparks still draw a line
                _raster.Line(p.X - p.VX * streak, p.Y - p.VY * streak, p.X, p.Y, 0.6f, 1.9f, p.Rgb, 0, EffectRaster.Mix(p.Rgb, hot, p.Life * 0.8f), bright);
            }
            else                                                   // flash of the burst
            {
                p.Life -= 0.07f * _k;
                if (p.Life <= 0) { Remove(i); continue; }
                _raster.Glow(p.X, p.Y, (10 + (1 - p.Life) * 30) * power, p.Rgb, p.Life * 0.75f);
            }
        }
    }

    private void Burst(float x, float y, uint rgb, float power)
    {
        ref var flash = ref Spawn();
        (flash.Kind, flash.X, flash.Y, flash.Life, flash.Rgb) = (2, x, y, 1, rgb);
        const int Count = 34;
        var second = Dice.Next(3) == 0 ? Ink(Party[Dice.Next(Party.Length)]) : rgb;    // some bursts have two colours
        for (var i = 0; i < Count; i++)
        {
            var angle = (i + Roll() * 0.8f) / Count * MathF.Tau;
            var speed = Roll(1.2f, 3.6f) * power;
            ref var spark = ref Spawn();
            (spark.Kind, spark.X, spark.Y, spark.Life, spark.Spin, spark.Phase) = (1, x, y, 1, Roll() * 0.012f, Turn());
            (spark.VX, spark.VY) = (MathF.Cos(angle) * speed, MathF.Sin(angle) * speed);
            spark.Rgb = i % 2 == 0 ? rgb : second;
        }
    }

    // ---- Bubbles: thin rims with a highlight, wobbling on their way up; some pop.
    private void Bubbles()
    {
        for (var wanted = Room(3000, 9, 40); _count < wanted;)
        {
            ref var bubble = ref Spawn();
            NewBubble(ref bubble);
            bubble.Y = Roll(0, H);
        }
        uint rim = Ink(0xAEE4FF), body = Ink(0x8CCBFF), shine = _light ? 0x3F7FC0u : 0xFFFFFFu;
        for (var i = 0; i < _count; i++)
        {
            ref var p = ref _p[i];
            p.Phase += 0.08f * _k;
            if (p.Life > 0)                                        // popping: the rim flies apart and fades
            {
                p.Life -= 0.16f * _k;
                if (p.Life <= 0) { NewBubble(ref p); continue; }
                _raster.Disc(p.X, p.Y, p.Size * (1.5f - p.Life * 0.5f), rim, p.Life * 0.6f, rim: 0.7f);
                continue;
            }
            p.X += (p.VX + MathF.Sin(p.Phase) * 0.35f) * _k;
            p.Y += p.VY * _k;
            if (p.Y < p.Aux) { p.Life = 1; continue; }
            var stretch = 1 + 0.05f * MathF.Sin(p.Phase * 2.3f);
            _raster.Glow(p.X, p.Y + p.Size * 0.25f, p.Size, body, 0.2f);
            _raster.Disc(p.X, p.Y, p.Size, rim, 0.62f, flat: MathF.Min(1, stretch), rim: 1);
            _raster.Disc(p.X - p.Size * 0.36f, p.Y - p.Size * 0.4f, p.Size * 0.17f, shine, 0.9f, flat: 0.8f);
            _raster.Disc(p.X + p.Size * 0.42f, p.Y + p.Size * 0.42f, p.Size * 0.09f, shine, 0.55f);
        }
    }

    private void NewBubble(ref Particle bubble)
    {
        bubble = default;
        bubble.Size = 2.2f + Roll() * Roll() * 7.5f;
        (bubble.X, bubble.Y, bubble.VY, bubble.VX, bubble.Phase) = (Roll(0, W), H + bubble.Size + Roll(0, 10), -Roll(0.35f, 1), Roll(-0.1f, 0.1f), Turn());
        bubble.Aux = Dice.Next(3) == 0 ? H * Roll(0.1f, 0.5f) : -bubble.Size - 2;      // one in three pops on the way
    }

    // ---- Comets: a bright head with a long fading tail that sheds a little dust.
    private void Comets()
    {
        var flying = 0;
        for (var i = 0; i < _count; i++) if (_p[i].Kind == 0) flying++;
        _next -= _k;
        if (flying < Room(7000, 3, 17) && (_next <= 0 || flying < 2))
        {
            _next = Roll(4, 16);
            ref var comet = ref Spawn();
            comet.Size = Roll(0.7f, 2);
            var speed = 2.2f + comet.Size * 1.6f + Roll(0, 2);
            if (W >= H) (comet.X, comet.Y, comet.VX, comet.VY) = (-10, Roll(0, H * 0.9f), speed, speed * Roll(0.01f, 0.06f));
            else (comet.X, comet.Y, comet.VX, comet.VY) = (Roll(0, W), -10, speed * Roll(-0.08f, 0.08f), speed);
            comet.Rgb = Ink(Dice.Next(4) == 0 ? 0xFFD9A0u : 0x7DB8FFu);
        }
        var white = _light ? 0x1F5FB8u : 0xF2F9FFu;
        for (var i = _count - 1; i >= 0; i--)
        {
            ref var p = ref _p[i];
            p.X += p.VX * _k; p.Y += p.VY * _k;
            if (p.Kind == 1)
            {
                p.Life -= 0.045f * _k;
                if (p.Life <= 0) { Remove(i); continue; }
                _raster.Disc(p.X, p.Y, 0.8f, p.Rgb, p.Life * 0.8f);
                continue;
            }
            float speed = MathF.Sqrt(p.VX * p.VX + p.VY * p.VY), dx = p.VX / speed, dy = p.VY / speed, tail = 34 + p.Size * 34;
            if (p.X - tail > W || p.Y - tail > H) { Remove(i); continue; }
            _raster.Line(p.X - dx * tail, p.Y - dy * tail, p.X, p.Y, 0.5f, p.Size * 2.6f, p.Rgb, 0, p.Rgb, 0.4f);
            _raster.Line(p.X - dx * tail * 0.6f, p.Y - dy * tail * 0.6f, p.X, p.Y, 0.4f, p.Size * 1.2f, p.Rgb, 0, white, 0.95f);
            _raster.Glow(p.X, p.Y, p.Size * 5, p.Rgb, 0.75f, core: true);
            _raster.Disc(p.X, p.Y, p.Size * 0.9f, white, 1);
            if (_count < 120 && Dice.Next(4) == 0)
            {
                var (x, y, vx, vy, rgb) = (p.X, p.Y, p.VX, p.VY, p.Rgb);
                ref var dust = ref Spawn();
                (dust.Kind, dust.X, dust.Y, dust.Life, dust.Rgb) = (1, x - dx * 8, y - dy * 8 + Roll(-1, 1), 1, rgb);
                (dust.VX, dust.VY) = (vx * 0.35f + Roll(-0.2f, 0.2f), vy * 0.35f + Roll(-0.25f, 0.25f));
            }
        }
    }

    // ---- Number tables kept between frames (noise lines, dye, letters).
    private float[]? _cells;
    private uint[]? _back;

    private float[] Buffer(int length)
    {
        return _cells ??= new float[length];
    }
}
