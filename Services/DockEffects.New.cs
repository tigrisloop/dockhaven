using System.Numerics;

namespace Dockhaven.Services;

/// <summary>
/// The eleven effects added in the last 1.2.0 batch: lava lamp, constellations, koi, jellyfish, ink in water, neon grid, dandelion seeds,
/// fire, soap film, city at night and paper planes.
/// </summary>
internal sealed partial class DockParticleEffect
{
    // ---- Lava lamp: warm blobs that heat up below, rise, cool at the top and sink, melting together when they meet.
    private void Lava()
    {
        const float Edge = 0.56f;
        for (var wanted = Room(3600, 5, 34); _count < wanted;)
        {
            ref var p = ref Spawn();
            (p.X, p.Y, p.Size, p.Phase, p.Aux) = ((_count - Roll()) * W / wanted, Roll(0, H), Roll(8, 17), Turn(), Roll());
            if (H > W) p.X = Roll(W * 0.1f, W * 0.9f);
        }
        int width = _raster.Width, height = _raster.Height;
        var scale = _raster.Scale;
        var field = Buffer(width * height);
        Array.Clear(field);
        for (var py = 0; py < height; py++)                        // the warm pools at the bottom and the top
        {
            float y = (py + 0.5f) / scale, low = 1 - (H - y) / 13, high = 1 - y / 9;
            var pool = MathF.Max(low, high);
            if (pool <= 0) continue;
            for (var px = 0; px < width; px++) field[py * width + px] = pool * (0.72f + 0.34f * MathF.Sin(px / scale * 0.045f + _time * 0.02f + (low > high ? 0 : 2)));
        }
        for (var i = 0; i < _count; i++)
        {
            ref var p = ref _p[i];
            p.Phase += 0.02f * _k;
            var place = Math.Clamp(p.Y / H, 0, 1);
            p.Aux += (place * place - p.Aux) * 0.014f * _k;        // warmer near the bottom
            p.VY += ((0.33f - p.Aux) * 0.05f - p.VY * 0.04f) * _k;
            p.Y = Math.Clamp(p.Y + p.VY * _k, -4, H + 4);
            p.X = Math.Clamp(p.X + MathF.Sin(p.Phase) * 0.1f * _k, 0, W);
            float r = p.Size * (1 + 0.07f * MathF.Sin(p.Phase * 2.1f)), reach = r * 2, tallness = 1 + MathF.Min(MathF.Abs(p.VY) * 0.25f, 0.3f);
            int left = Math.Max(0, (int)((p.X - reach) * scale)), right = Math.Min(width - 1, (int)((p.X + reach) * scale));
            int top = Math.Max(0, (int)((p.Y - reach * tallness) * scale)), bottom = Math.Min(height - 1, (int)((p.Y + reach * tallness) * scale));
            for (var py = top; py <= bottom; py++)
            {
                var dy = ((py + 0.5f) / scale - p.Y) / tallness;
                for (var px = left; px <= right; px++)
                {
                    var dx = (px + 0.5f) / scale - p.X;
                    var near = 1 - (dx * dx + dy * dy) / (reach * reach);
                    if (near > 0) field[py * width + px] += near * near;
                }
            }
        }
        uint hot = 0xFFD257, warm = 0xFF6A3D, cool = 0xE0337F, halo = Ink(0xFF5A4A);
        var sharp = 9f / scale;
        for (var py = 0; py < height; py++)
        {
            var body = EffectRaster.Mix(cool, warm, py / (float)height * 1.2f);
            var row = _raster.Pixels.AsSpan(py * _raster.Width, width);
            for (var px = 0; px < width; px++)
            {
                var v = field[py * width + px];
                if (v < 0.08f) continue;
                var inside = Math.Clamp((v - Edge) * sharp + 0.5f, 0, 1);
                var pixel = EffectRaster.Pack(halo, MathF.Min(v / Edge, 1) * MathF.Min(v / Edge, 1) * 0.3f);
                if (inside > 0) EffectRaster.Over(ref pixel, EffectRaster.Pack(EffectRaster.Mix(body, hot, (v - Edge) * 1.15f), inside * 0.92f));
                row[px] = pixel;
            }
        }
    }

    // ---- Constellations: drifting stars that join up with fine lines when they come near, with lights running along the lines.
    private void Constellations()
    {
        const float Reach = 82;
        var stars = Room(2300, 9, 58);
        while (_count < stars)
        {
            ref var p = ref Spawn();
            (p.X, p.Y, p.Size, p.Phase) = (Roll(0, W), Roll(0, H), Roll(1, 2), Turn());
            (p.VX, p.VY) = (Roll(-0.3f, 0.3f), Roll(-0.17f, 0.17f));
        }
        uint line = Ink(0x86B4FF), star = Ink(0xE6F0FF), light = _light ? 0xC2560Au : 0xFFE3A3u;
        for (var i = 0; i < stars; i++)
        {
            ref var p = ref _p[i];
            p.Phase += 0.05f * _k;
            p.X += p.VX * _k; p.Y += p.VY * _k;
            if (p.X < -14) p.X = W + 12; else if (p.X > W + 14) p.X = -12;
            if (p.Y < 5) p.VY = MathF.Abs(p.VY); else if (p.Y > H - 5) p.VY = -MathF.Abs(p.VY);
        }
        for (var i = 0; i < stars; i++)
            for (var j = i + 1; j < stars; j++)
            {
                float dx = _p[i].X - _p[j].X, dy = _p[i].Y - _p[j].Y, away = dx * dx + dy * dy;
                if (away >= Reach * Reach) continue;
                var near = 1 - MathF.Sqrt(away) / Reach;
                _raster.Line(_p[i].X, _p[i].Y, _p[j].X, _p[j].Y, 0.9f, 0.9f, line, near * 0.85f, line, near * 0.85f);
                if (_count < stars + 12 && Dice.Next(500) == 0)
                {
                    ref var runner = ref Spawn();
                    (runner.Kind, runner.Layer, runner.Aux) = (1, i, j);
                }
            }
        for (var i = _count - 1; i >= stars; i--)                  // the running lights
        {
            ref var p = ref _p[i];
            p.Life += 0.035f * _k;
            ref var a = ref _p[p.Layer];
            ref var b = ref _p[(int)p.Aux];
            if (p.Life >= 1 || Vector2.DistanceSquared(new(a.X, a.Y), new(b.X, b.Y)) > Reach * Reach) { Remove(i); continue; }
            _raster.Glow(a.X + (b.X - a.X) * p.Life, a.Y + (b.Y - a.Y) * p.Life, 5, light, MathF.Sin(p.Life * MathF.PI), core: true);
        }
        for (var i = 0; i < stars; i++)
        {
            ref var p = ref _p[i];
            var pulse = 0.75f + 0.25f * MathF.Sin(p.Phase);
            _raster.Glow(p.X, p.Y, p.Size * 4.6f, line, 0.5f * pulse);
            _raster.Disc(p.X, p.Y, p.Size, star, pulse);
        }
    }

    // ---- Koi: fish seen from above that bend as they swim, over slow rings on the water.
    private static readonly float[] KoiShape = [0.30f, 0.78f, 0.98f, 1, 0.97f, 0.88f, 0.76f, 0.62f, 0.48f, 0.34f, 0.22f, 0.13f];
    private static readonly (uint Body, uint Patch)[] KoiColours = [(0xFFF6EC, 0xF2561D), (0xFF9A3C, 0xFFE9CF), (0xFFF3E6, 0x2C2F3A), (0xF7C64A, 0xFFF7DA), (0xFFFFFF, 0xE23B2E)];

    private void Koi()
    {
        const int Bones = 12;
        var tall = H > W;
        float along = tall ? H : W, across = tall ? W : H;
        var fish = (int)Math.Clamp(along / 170, 2, 9);
        while (_count < fish)
        {
            ref var p = ref Spawn();
            p.Size = MathF.Min(Roll(38, 56), across * 0.8f);      // length
            p.Layer = (_count - 1) % KoiColours.Length;
            p.Kind = Dice.Next(2) * 2 - 1;                         // which way it swims
            var at = (_count - Roll(0.2f, 0.8f)) * along / fish;
            (p.X, p.Y) = tall ? (Roll(W * 0.25f, W * 0.75f), at) : (at, Roll(H * 0.25f, H * 0.75f));
            (p.Phase, p.Spin, p.VX) = (Turn(), Turn(), Roll(0.75f, 1.25f));
            p.Aux = Bearing(p, tall);
        }
        // Rings where something touched the water.
        _next -= _k;
        if (_next <= 0 && _count < fish + 8)
        {
            _next = Roll(25, 70) * 700 / MathF.Max(along, 300);
            ref var ring = ref Spawn();
            (ring.Kind, ring.X, ring.Y, ring.Life) = (0, Roll(0, W), Roll(0, H), 1);
        }
        var water = Ink(0xBFE6FF);
        for (var i = _count - 1; i >= fish; i--)
        {
            ref var ring = ref _p[i];
            ring.Life -= 0.014f * _k;
            if (ring.Life <= 0) { Remove(i); continue; }
            var grown = 1 - ring.Life;
            _raster.Disc(ring.X, ring.Y, 3 + grown * 34, water, ring.Life * 0.42f, rim: 1);
            if (grown > 0.2f) _raster.Disc(ring.X, ring.Y, 3 + (grown - 0.2f) * 34, water, ring.Life * 0.28f, rim: 1);
        }
        Span<Vector2> spine = stackalloc Vector2[Bones], side = stackalloc Vector2[Bones], shape = stackalloc Vector2[Bones * 2], fin = stackalloc Vector2[5];
        for (var i = 0; i < fish; i++)
        {
            ref var p = ref _p[i];
            p.Spin += 0.017f * _k;
            var want = Bearing(p, tall);
            var turn = Math.Clamp((want - p.Aux) * 0.05f, -0.03f, 0.03f);
            p.Aux += turn * _k;
            p.VY += (turn - p.VY) * 0.1f * _k;                     // the body follows the turn
            var speed = p.VX * (1 + 0.35f * MathF.Sin(p.Spin * 1.7f));
            p.Phase += (0.12f + speed * 0.12f) * _k;
            p.X += MathF.Cos(p.Aux) * speed * _k;
            p.Y += MathF.Sin(p.Aux) * speed * _k;
            var out1 = p.Size + 6;
            if (tall) { if (p.Y > H + out1) p.Y = -out1; else if (p.Y < -out1) p.Y = H + out1; p.X = Math.Clamp(p.X, 6, W - 6); }
            else { if (p.X > W + out1) p.X = -out1; else if (p.X < -out1) p.X = W + out1; p.Y = Math.Clamp(p.Y, 6, H - 6); }

            // The backbone: from the nose backwards, bending with the turn and swinging more towards the tail.
            var bone = p.Size * 0.8f / (Bones - 1);
            var point = new Vector2(p.X, p.Y);
            var angle = p.Aux + MathF.PI;
            for (var b = 0; b < Bones; b++)
            {
                var (sin, cos) = MathF.SinCos(angle);
                spine[b] = point;
                side[b] = new(-sin, cos);
                point += new Vector2(cos, sin) * bone;
                angle += -p.VY * 3.2f + MathF.Cos(p.Phase - b * 0.52f) * 0.022f * b;
            }
            var half = p.Size * 0.115f;
            var (body, patch) = KoiColours[p.Layer];
            if (_light) body = EffectRaster.Mix(body, 0xE08A4A, 0.35f);
            // Shadow on the ground of the pond.
            Skin(shape, spine, side, 0, Bones - 1, half, new(3, 5));
            _raster.Fill(shape, 0x02101C, 0.24f);
            // Fins: a pair behind the head that paddle, and the split tail.
            var finned = EffectRaster.Mix(body, patch, 0.25f);
            for (var hand = -1; hand <= 1; hand += 2)
            {
                var paddle = 0.65f + 0.3f * MathF.Sin(p.Phase * 0.8f + hand);
                Vector2 root = spine[3] + side[3] * (half * 0.8f * hand), back = Vector2.Normalize(spine[4] - spine[3]), sideways = side[3] * hand;
                fin[0] = root;
                fin[1] = root + (sideways * paddle + back * 0.25f) * p.Size * 0.17f;
                fin[2] = root + (sideways * paddle * 0.9f + back * 0.75f) * p.Size * 0.19f;
                fin[3] = root + (sideways * paddle * 0.45f + back * 0.95f) * p.Size * 0.15f;
                fin[4] = root + back * p.Size * 0.1f;
                _raster.Fill(fin, finned, 0.6f);
                Vector2 tail = spine[^1], end = Vector2.Normalize(spine[^1] - spine[^2]), lobe = side[^1] * hand;
                fin[0] = spine[^2];
                fin[1] = tail + (end * 0.35f + lobe * 0.3f) * p.Size * 0.2f;
                fin[2] = tail + (end * 1.15f + lobe * 0.62f) * p.Size * 0.2f;
                fin[3] = tail + (end * 0.95f + lobe * 0.28f) * p.Size * 0.2f;
                fin[4] = tail + end * p.Size * 0.09f;
                _raster.Fill(fin, finned, 0.68f);
            }
            Skin(shape, spine, side, 0, Bones - 1, half, default);
            _raster.Fill(shape, body, 0.97f);
            // Patches of the second colour, each fish its own.
            Patch(shape, spine, side, 1, 3 + p.Layer % 2, half * 0.86f, patch);
            Patch(shape, spine, side, 5, 7 + (p.Layer + 1) % 2, half * 0.9f, patch);
            if (p.Layer != 1) Patch(shape, spine, side, 9, 10, half * 0.8f, patch);
            _raster.Line(spine[2].X, spine[2].Y, spine[5].X, spine[5].Y, half * 0.1f, half * 0.34f, 0xFFFFFF, 0.05f, 0xFFFFFF, 0.38f);   // a sheen along the back
            _raster.Line(spine[5].X, spine[5].Y, spine[9].X, spine[9].Y, half * 0.34f, half * 0.1f, 0xFFFFFF, 0.38f, 0xFFFFFF, 0.05f);
            for (var hand = -1; hand <= 1; hand += 2)
            {
                var eye = spine[1] + side[1] * (half * 0.5f * hand);
                _raster.Disc(eye.X, eye.Y, 0.9f, 0x15181F, 0.95f);
            }
        }

        float Bearing(in Particle p, bool vertical)
        {
            // Along the dock with a slow wander, and back towards the middle line near an edge.
            var middle = vertical ? (W / 2 - p.X) / W : (H / 2 - p.Y) / H;
            var lean = MathF.Sin(p.Spin) * 0.3f + MathF.Sin(p.Spin * 0.43f + p.Layer) * 0.2f + middle * 1.1f * (vertical ? -p.Kind : p.Kind);
            return (vertical ? p.Kind * MathF.PI / 2 : p.Kind > 0 ? 0 : MathF.PI) + lean;
        }

        static void Skin(Span<Vector2> shape, ReadOnlySpan<Vector2> spine, ReadOnlySpan<Vector2> side, int from, int to, float half, Vector2 shift)
        {
            var n = to - from + 1;
            for (var b = 0; b < shape.Length / 2; b++)
            {
                var at = from + Math.Min(b, n - 1);
                shape[b] = spine[at] + side[at] * (half * KoiShape[at]) + shift;
                shape[^(b + 1)] = spine[at] - side[at] * (half * KoiShape[at]) + shift;
            }
        }

        void Patch(Span<Vector2> shape, ReadOnlySpan<Vector2> spine, ReadOnlySpan<Vector2> side, int from, int to, float half, uint rgb)
        {
            Skin(shape, spine, side, from, to, half, default);
            // Round the ends: pull the first and last points towards the backbone.
            var nose = spine[from] + (spine[from] - spine[from + 1]) * 0.45f;
            var last = spine[to] + (spine[to] - spine[to - 1]) * 0.45f;
            shape[0] = Vector2.Lerp(shape[0], nose, 0.55f);
            shape[^1] = Vector2.Lerp(shape[^1], nose, 0.55f);
            for (var b = to - from; b < shape.Length / 2; b++)
            {
                shape[b] = Vector2.Lerp(shape[b], last, b == to - from ? 0.35f : 0.8f);
                shape[^(b + 1)] = Vector2.Lerp(shape[^(b + 1)], last, b == to - from ? 0.35f : 0.8f);
            }
            _raster.Fill(shape, rgb, 0.92f);
        }
    }

    // ---- Jellyfish: see-through bells that push themselves up in slow beats, trailing long threads.
    private static readonly uint[] JellyColours = [0xB48CFF, 0x62D9FF, 0xFF8FCB, 0x7FA6FF];

    private void Jellyfish()
    {
        var jellies = Room(6800, 3, 18);
        while (_count < jellies)
        {
            ref var p = ref Spawn();
            (p.X, p.Y, p.Size, p.Phase, p.Rgb) = ((_count - Roll(0.1f, 0.9f)) * W / jellies, Roll(0, H * 1.2f), Roll(8, 13.5f), Turn(), Ink(JellyColours[_count % 4]));
            if (H > W) (p.X, p.Y) = (Roll(W * 0.2f, W * 0.8f), (_count - Roll()) * H / jellies);
            p.Aux = Turn();
        }
        while (_count < jellies + Room(4200, 6, 30))               // plankton
        {
            ref var p = ref Spawn();
            (p.Kind, p.X, p.Y, p.VX, p.VY, p.Phase) = (1, Roll(0, W), Roll(0, H), Roll(-0.12f, 0.12f), -Roll(0.03f, 0.14f), Turn());
        }
        const int Arch = 12, Links = 8;
        Span<Vector2> bell = stackalloc Vector2[Arch + 7];
        uint mote = Ink(0x9FE8FF), white = _light ? 0xFFFFFFu : 0xF4F0FFu;
        for (var i = _count - 1; i >= 0; i--)
        {
            ref var p = ref _p[i];
            if (p.Kind == 1)
            {
                p.Phase += 0.05f * _k; p.X += p.VX * _k; p.Y += p.VY * _k;
                if (p.Y < -3 || p.X < -3 || p.X > W + 3) (p.X, p.Y) = (Roll(0, W), H + 2);
                _raster.Glow(p.X, p.Y, 2, mote, 0.3f + 0.3f * MathF.Sin(p.Phase));
                continue;
            }
            p.Phase += 0.085f * _k;
            p.Aux += 0.011f * _k;
            var squeeze = 0.5f + 0.5f * MathF.Sin(p.Phase);        // 1 = pulled in
            var push = MathF.Max(0, MathF.Cos(p.Phase));           // it moves while it pulls in
            p.VY += (-push * 0.075f - p.VY * 0.05f) * _k;
            p.VX = MathF.Sin(p.Aux) * 0.22f;
            p.X += p.VX * _k; p.Y += (p.VY + 0.1f) * _k;
            var length = p.Size * 3.1f;
            if (p.Y < -length - 4) (p.X, p.Y) = (Math.Clamp(p.X + Roll(-60, 60), 8, W - 8), H + p.Size + 2);
            float wide = p.Size * (1.08f - 0.26f * squeeze), high = p.Size * (0.88f + 0.24f * squeeze), lean = p.VX * 0.9f;
            var (sin, cos) = MathF.SinCos(lean);
            float px0 = p.X, py0 = p.Y;
            _raster.Glow(p.X, p.Y - high * 0.3f, p.Size * 2.3f, p.Rgb, 0.36f);
            // Threads follow the beat a little later, link by link.
            for (var thread = 0; thread < 6; thread++)
            {
                var frill = thread is 2 or 3;                      // two broad arms in the middle, four thin threads outside
                var x0 = (thread - 2.5f) / 2.5f * wide * 0.82f;
                var from = new Vector2(p.X + x0 * cos, p.Y + x0 * sin);
                var reach = length * (frill ? 0.72f : 1 - MathF.Abs(thread - 2.5f) * 0.09f);
                for (var link = 1; link <= Links; link++)
                {
                    var t = link / (float)Links;
                    var swing = MathF.Sin(p.Phase - t * 3.1f + thread * 0.9f) * p.Size * 0.26f * t + x0 * (0.15f - 0.45f * squeeze) * t - p.VX * t * 9;
                    var to = new Vector2(p.X + x0 * cos + swing - sin * reach * t, p.Y + x0 * sin + reach * t * (1 - 0.14f * squeeze));
                    var alpha = (1 - t) * (frill ? 0.62f : 0.7f) + 0.04f;
                    _raster.Line(from.X, from.Y, to.X, to.Y, frill ? 2.6f * (1.1f - t) : 0.8f, frill ? 2.6f * (1 - t) : 0.6f, p.Rgb, alpha, p.Rgb, alpha);
                    from = to;
                }
            }
            for (var a = 0; a <= Arch; a++)                        // the dome from right to left, then its scalloped hem back
            {
                var (up, side) = MathF.SinCos(a * MathF.PI / Arch);
                Put(bell, a, side * wide, -MathF.Pow(MathF.Max(up, 0), 0.8f) * high);
            }
            for (var hem = 0; hem < 6; hem++) Put(bell, Arch + 1 + hem, (hem - 2.5f) / 3 * wide, hem % 2 == 0 ? 1.7f : 0.2f);
            _raster.Fill(bell, EffectRaster.Mix(p.Rgb, white, 0.55f), 0.62f, p.Rgb, 0.4f);
            for (var a = 0; a <= Arch; a++)                        // a lit rim and the round organs inside
            {
                var (up, side) = MathF.SinCos(a * MathF.PI / Arch);
                Put(bell, a, side * wide * 0.96f, -MathF.Pow(MathF.Max(up, 0), 0.8f) * high * 0.97f);
                if (a > 0) _raster.Line(bell[a - 1].X, bell[a - 1].Y, bell[a].X, bell[a].Y, 0.9f, 0.9f, EffectRaster.Mix(p.Rgb, white, 0.7f), 0.75f, EffectRaster.Mix(p.Rgb, white, 0.7f), 0.75f);
            }
            for (var dot = -1; dot <= 1; dot++)
                _raster.Glow(p.X + dot * wide * 0.36f, p.Y - high * (dot == 0 ? 0.5f : 0.42f), p.Size * 0.3f, white, 0.75f);

            void Put(Span<Vector2> target, int at, float x, float y) => target[at] = new(px0 + x * cos - y * sin, py0 + x * sin + y * cos);
        }
    }

    // ---- Ink in water: drops of colour that fall in, curl in the current, spread and thin out.
    private static readonly uint[] InkColours = [0x36C6FF, 0xFF4FA3, 0xFFB03A];
    private static readonly float[] SineTable = [.. Enumerable.Range(0, 1024).Select(i => MathF.Sin(i * MathF.Tau / 1024))];
    private static float FastSin(float angle) => SineTable[(int)(angle * (1024 / MathF.Tau) + 1048576) & 1023];

    private void InkInWater()
    {
        const float scale = 0.4f;
        var small = Small(scale);
        int width = small.Width, height = small.Height, size = width * height * 3;
        _cells ??= new float[size * 2];
        var now = _cells.AsSpan((_frame & 1) * size, size);
        var next = _cells.AsSpan((++_frame & 1) * size, size);
        // The slow current everywhere, worked out for blocks of 2 x 2 cells.
        var t = _time * 0.03f;
        int across = width / 2 + 2, blocks = across * (height / 2 + 2);
        if (_flow?.Length != blocks * 2) _flow = new float[blocks * 2];
        for (var i = 0; i < blocks; i++)
        {
            float x = i % across * 2 / scale, y = i / across * 2 / scale;
            // Waves in unlike directions, one bending the others: no straight borders between the swirls.
            float bend = 1.4f * FastSin(0.031f * x + 0.017f * y - t * 0.7f), a = FastSin(0.069f * x + 0.012f * y + t + bend), b = FastSin(0.026f * x + 0.07f * y - t * 1.3f - bend), c = FastSin(-0.044f * x + 0.052f * y + t * 0.9f + bend * 0.6f), d = FastSin(0.131f * x + 0.092f * y - t * 1.9f + bend);
            _flow[i * 2] = -0.06f * a - 0.33f * b - 0.28f * c - 0.15f * d + 0.06f;
            _flow[i * 2 + 1] = 0.36f * a + 0.12f * b - 0.23f * c + 0.22f * d + 0.05f;
        }
        // New drops; each falls, and the water it pushes away curls back around it: that rolls the ink into a mushroom.
        _next -= _k;
        if (_next <= 0 && _count < 40)
        {
            _next = Roll(12, 26) * 34000 / MathF.Max(W * H, 12000);
            ref var drop = ref Spawn();
            (drop.X, drop.Y, drop.VX, drop.VY, drop.Life, drop.Layer, drop.Size) = (Roll(0, W), H > W ? Roll(-0.05f, 0.9f) * H : -4, Roll(-0.35f, 0.35f), Roll(1.9f, 3), 1, Dice.Next(3), Roll(2.4f, 4.4f));
        }
        for (var i = _count - 1; i >= 0; i--)
        {
            ref var p = ref _p[i];
            p.Life -= 0.016f * _k;
            if (p.Life <= 0) { Remove(i); continue; }
            var slow = MathF.Pow(0.97f, _k);
            p.VX *= slow; p.VY *= slow;
            p.X += p.VX * _k; p.Y += p.VY * _k;
            float curl = p.Size * 3.2f, r = p.Size * (1.7f - p.Life * 0.7f), wide = r * 1.8f;
            for (int by = Math.Max(0, (int)((p.Y - curl * 2) * scale / 2)), end = Math.Min(height / 2 + 1, (int)((p.Y + curl * 2) * scale / 2) + 1); by <= end; by++)
                for (int bx = Math.Max(0, (int)((p.X - curl * 2) * scale / 2)), last = Math.Min(across - 1, (int)((p.X + curl * 2) * scale / 2) + 1); bx <= last; bx++)
                {
                    float dx = (bx * 2 / scale - p.X) / curl, dy = (by * 2 / scale - p.Y) / curl, near = MathF.Exp(-dx * dx - dy * dy);
                    _flow[(by * across + bx) * 2] += p.VY * 2 * dx * dy * near;
                    _flow[(by * across + bx) * 2 + 1] += p.VY * (1 - 2 * dx * dx) * near;
                }
            if (p.Life < 0.45f) continue;                          // empty: only its push is left
            for (int py = Math.Max(0, (int)((p.Y - wide) * scale)), end = Math.Min(height - 1, (int)((p.Y + wide) * scale)); py <= end; py++)
                for (int px = Math.Max(0, (int)((p.X - wide) * scale)), last = Math.Min(width - 1, (int)((p.X + wide) * scale)); px <= last; px++)
                {
                    float dx = (px + 0.5f) / scale - p.X, dy = (py + 0.5f) / scale - p.Y, near = 1 - (dx * dx + dy * dy) / (wide * wide);
                    if (near > 0) now[(py * width + px) * 3 + p.Layer] += near * near * (p.Life - 0.4f) * 0.55f * _k;
                }
        }
        // Every cell takes the colour from where its water came.
        var fade = MathF.Pow(0.988f, _k);
        for (var py = 0; py < height; py++)
        {
            var row = small.Pixels.AsSpan(py * small.Width, width);
            for (var px = 0; px < width; px++)
            {
                var block = (py / 2 * across + px / 2) * 2;
                float bx = (px & 1) * 0.5f, by = (py & 1) * 0.5f;
                float u = Blend(block, bx, by) * _k, v = Blend(block + 1, bx, by) * _k;
                float fx = Math.Clamp(px - u * scale, 0, width - 1.001f), fy = Math.Clamp(py - v * scale, 0, height - 1.001f);
                int ix = (int)fx, iy = (int)fy, at = (iy * width + ix) * 3, below = iy + 1 < height ? at + width * 3 : at, right = ix + 1 < width ? 3 : 0, target = (py * width + px) * 3;
                fx -= ix; fy -= iy;
                float w00 = (1 - fx) * (1 - fy) * fade, w10 = fx * (1 - fy) * fade, w01 = (1 - fx) * fy * fade, w11 = fx * fy * fade;
                var d0 = now[at] * w00 + now[at + right] * w10 + now[below] * w01 + now[below + right] * w11;
                var d1 = now[at + 1] * w00 + now[at + right + 1] * w10 + now[below + 1] * w01 + now[below + right + 1] * w11;
                var d2 = now[at + 2] * w00 + now[at + right + 2] * w10 + now[below + 2] * w01 + now[below + right + 2] * w11;
                (next[target], next[target + 1], next[target + 2]) = (d0, d1, d2);
                var all = d0 + d1 + d2;
                if (all < 0.01f) continue;
                var rgb = EffectRaster.Mix(EffectRaster.Mix(InkColours[0], InkColours[1], d1 / (d0 + d1 + 0.001f)), InkColours[2], d2 / all);
                row[px] = EffectRaster.Pack(rgb, MathF.Min(1.6f * all / (0.55f + all), 0.94f));
            }
        }
        _raster.Stretch(small);

        float Blend(int at, float right, float down)
        {
            float top = _flow![at] + (_flow[at + 2] - _flow[at]) * right, low = _flow[at + across * 2] + (_flow[at + across * 2 + 2] - _flow[at + across * 2]) * right;
            return top + (low - top) * down;
        }
    }

    private int _frame;
    private float[]? _flow;

    // ---- Neon grid: a glowing floor that runs towards you, under a striped sun.
    private void Neon()
    {
        var floor = MathF.Min(H * 0.62f, 90);
        float horizon = H - floor, middle = W / 2, pink = _time * 0.02f % 1;
        uint line = Ink(0xFF3FC6), glow = Ink(0xB23CFF), sky = Ink(0x4CC8FF);
        if (_back is null) LayFloor(horizon, floor, line, glow);
        _back.AsSpan().CopyTo(_raster.Pixels);
        for (var wanted = Room(4200, 6, 30); _count < wanted;)     // a few stars over the horizon
        {
            ref var p = ref Spawn();
            (p.X, p.Y, p.Phase) = (Roll(0, W), Roll() * horizon * 0.9f, Turn());
        }
        for (var i = 0; i < _count; i++) _raster.Glow(_p[i].X, _p[i].Y, 1.9f, sky, 0.4f + 0.35f * MathF.Sin(_p[i].Phase + _time * 0.07f), core: true);
        // The sun, cut into stripes that slide down.
        var sun = MathF.Min(MathF.Min(horizon * 1.05f, 44), W * 0.4f);
        _raster.Glow(middle, horizon, sun * 2.1f, Ink(0xFF4FA0), 0.5f);
        for (var y = 0f; y < sun; y += 1 / _raster.Scale)
        {
            var up = y / sun;                                      // 0 at the horizon
            var stripe = (up * 6.5f + _time * 0.018f) % 1;
            var gap = 0.62f * (1 - up * 1.25f);
            if (stripe < gap) continue;
            var half = MathF.Sqrt(1 - up * up) * sun;
            _raster.Box(middle - half, horizon - y - 1 / _raster.Scale, half * 2, 1 / _raster.Scale, EffectRaster.Mix(0xFF3D8B, 0xFFD35C, up), 0.95f);
        }
        // Mountains far away
        Span<Vector2> hill = stackalloc Vector2[3];
        for (var x = -20f; x < W + 40; x += 46)
        {
            var peak = 5 + 11 * EffectRaster.Noise(x * 0.37f, 3, 0);
            if (MathF.Abs(x - middle) < sun * 1.5f) peak *= 0.45f;
            (hill[0], hill[1], hill[2]) = (new(x - 34, horizon), new(x + 8 * EffectRaster.Noise(x, 1, 0), horizon - MathF.Min(peak, horizon * 0.6f)), new(x + 34, horizon));
            _raster.Fill(hill, 0x3A1466, 0.85f, 0x16062E, 0.85f);
            _raster.Line(hill[0].X, hill[0].Y, hill[1].X, hill[1].Y, 0.7f, 0.7f, sky, 0.1f, sky, 0.75f);
            _raster.Line(hill[1].X, hill[1].Y, hill[2].X, hill[2].Y, 0.7f, 0.7f, sky, 0.75f, sky, 0.1f);
        }
        for (var i = 0; i < 9; i++)                                // the cross lines come nearer, faster and faster
        {
            var z = (i + pink) / 9;
            float y = horizon + floor * z * z * z * 1.02f, alpha = 0.25f + 0.7f * z;
            _raster.Box(0, y - 1.6f * z - 0.4f, W, 3.2f * z + 0.8f, glow, alpha * 0.3f);
            _raster.Box(0, y - 0.6f * z, W, 0.45f + 0.9f * z, line, alpha);
        }
        _raster.Box(0, horizon - 0.7f, W, 1.4f, Ink(0xFFB3EA), 0.9f);
    }

    /// <summary>The floor and its lines that run away from you stand still, so they are drawn once and copied into each frame.</summary>
    private void LayFloor(float horizon, float floor, uint line, uint glow)
    {
        var middle = W / 2;
        _raster.Box(0, horizon, W, floor, 0x2A0A4A, _light ? 0.94f : 0.6f, 0x12042A, _light ? 0.94f : 0.45f);
        // Lines that run away from you all meet beyond the middle of the horizon. Each row knows how far apart they are there.
        const float Gap = 44, Far = 0.2f;
        for (var py = Math.Max(0, (int)(horizon * _raster.Scale)); py < _raster.Height; py++)
        {
            var t = Math.Clamp(((py + 0.5f) / _raster.Scale - horizon) / floor, 0, 1);
            float apart = Gap * (Far + (1 - Far) * t), slope = Gap * (1 - Far) / floor / apart, thin = 0.45f + 0.35f * t, power = 0.25f + 0.7f * t;
            var row = _raster.Pixels.AsSpan(py * _raster.Width, _raster.Width);
            float turn = 1 / (apart * _raster.Scale), at = (0.5f / _raster.Scale - middle) / apart + (int)(middle / apart) + 1.5f;
            for (var px = 0; px < row.Length; px++, at += turn)
            {
                var off = MathF.Abs(at - (int)at - 0.5f) * apart;
                var x = (px + 0.5f) / _raster.Scale - middle;
                var lean = x * slope;
                var steep = 1 / MathF.Sqrt(1 + lean * lean);       // lines far to the side lie flat: thinner across, and fainter so they do not run together
                off *= steep;
                if (off >= 3.2f) continue;
                var fade = power * MathF.Min(1, steep * 3.2f);
                var cover = Math.Clamp((thin - off) * _raster.Scale + 0.5f, 0, 1);
                EffectRaster.Over(ref row[px], EffectRaster.Pack(glow, fade * 0.34f * (1 - off / 3.2f)));
                if (cover > 0) EffectRaster.Over(ref row[px], EffectRaster.Pack(line, fade * cover));
            }
        }
        _back = [.. _raster.Pixels];
    }

    // ---- Dandelion seeds: little parachutes that ride the wind and turn as they go.
    private void Dandelions()
    {
        const int Hairs = 13;
        for (var wanted = Room(3200, 6, 42); _count < wanted;)
        {
            ref var p = ref Spawn();
            (p.Size, p.X, p.Y, p.Phase, p.Spin) = (Roll(0.55f, 1.25f), Roll(0, W), Roll(0, H), Turn(), Roll(0.02f, 0.045f));
            (p.VX, p.VY) = (0.35f + p.Size * 0.45f, Roll(-0.12f, 0.14f));
        }
        var gust = 1 + 0.75f * MathF.Sin(_time * 0.013f) + 0.35f * MathF.Sin(_time * 0.031f + 2);
        uint hair = Ink(0xFFFFFF), seed = _light ? 0x6B4A22u : 0xD9B27Au;
        for (var i = 0; i < _count; i++)
        {
            ref var p = ref _p[i];
            p.Phase += p.Spin * _k;
            p.X += p.VX * gust * _k;
            p.Y += (p.VY + MathF.Sin(p.Phase) * 0.3f) * _k;
            if (p.X > W + 18) (p.X, p.Y) = (-16, Roll(0, H));
            if (p.Y < -14) p.Y = H + 12; else if (p.Y > H + 16) p.Y = -12;
            var tilt = 0.28f * gust + MathF.Sin(p.Phase * 1.4f) * 0.25f;
            var alpha = 0.35f + 0.6f * (p.Size - 0.55f) / 0.7f;    // small ones are far away
            var (sin, cos) = MathF.SinCos(tilt);
            float stem = 9.5f * p.Size, reach = 8.5f * p.Size, seedX = p.X - sin * stem, seedY = p.Y + cos * stem;
            _raster.Line(p.X, p.Y, seedX, seedY, 0.6f, 0.7f, hair, alpha * 0.8f, hair, alpha * 0.8f);
            _raster.Line(seedX, seedY, seedX - sin * 3 * p.Size, seedY + cos * 3 * p.Size, 1.7f * p.Size, 0.8f * p.Size, seed, alpha, seed, alpha);
            _raster.Glow(p.X + sin * reach * 0.4f, p.Y - cos * reach * 0.4f, reach, hair, alpha * 0.16f);
            for (var h = 0; h < Hairs; h++)
            {
                var open = (h / (Hairs - 1f) - 0.5f) * (2.75f + 0.2f * MathF.Sin(p.Phase * 2));
                var (s, c) = MathF.SinCos(tilt + open);
                var long1 = reach * (0.86f + 0.14f * MathF.Cos(open * 1.5f)) * (h % 2 == 0 ? 1 : 0.86f);
                float x = p.X + s * long1, y = p.Y - c * long1;
                _raster.Line(p.X, p.Y, x, y, 0.55f, 0.45f, hair, alpha * 0.55f, hair, alpha * 0.85f);
                _raster.Disc(x, y, 0.75f * p.Size, hair, alpha * 0.8f);
            }
        }
    }

    // ---- Fire: a low line of flames along the bottom, with sparks.
    private uint[]? _flames;

    private void Fire()
    {
        if (_flames is null)
        {
            _flames = new uint[256];
            for (var i = 0; i < 256; i++)
            {
                var heat = i / 255f;
                var rgb = heat < 0.4f ? EffectRaster.Mix(0xB0140A, 0xF0400F, heat / 0.4f) : heat < 0.72f ? EffectRaster.Mix(0xF0400F, 0xFFA322, (heat - 0.4f) / 0.32f) : EffectRaster.Mix(0xFFA322, 0xFFF3B8, (heat - 0.72f) / 0.28f);
                var solid = Math.Clamp(heat * 2.4f, 0, 1);
                _flames[i] = EffectRaster.Pack(rgb, solid * solid * (3 - 2 * solid) * 0.94f);
            }
        }
        const float scale = 0.45f;
        var small = Small(scale);
        int width = small.Width, height = small.Height, size = width * height;
        _cells ??= new float[size * 2];
        var now = _cells.AsSpan((_frame & 1) * size, size);
        var next = _cells.AsSpan((++_frame & 1) * size, size);
        var reach = MathF.Min(H, 100);
        var t = _time * 0.03f;
        // Heat is lit along the bottom and carried up by its own draught; it cools on the way, faster in some places, which cuts it into tongues.
        for (var py = 0; py < height; py++)
        {
            float y = (height - 1 - py) / scale, swing = MathF.Min(y / 14, 1);
            var row = small.Pixels.AsSpan(py * small.Width, width);
            for (var px = 0; px < width; px++)
            {
                float x = px / scale, heat;
                if (y < 3.5f) heat = 0.5f + 0.62f * EffectRaster.Noise(x * 0.035f, t * 1.3f, 5);
                else
                {
                    var side = swing * (0.75f * FastSin(x * 0.052f + y * 0.09f + t * 6) + 0.6f * FastSin(x * 0.115f - y * 0.13f - t * 9 + 2));
                    var rise = 1.5f + 2 * MathF.Min(now[py * width + px], 1);
                    float fx = Math.Clamp(px - side * _k * scale, 0, width - 1.001f), fy = MathF.Min(py + rise * _k * scale, height - 1.001f);
                    int ix = (int)fx, iy = (int)fy, at = iy * width + ix, right = ix + 1 < width ? 1 : 0, below = iy + 1 < height ? width : 0;
                    fx -= ix; fy -= iy;
                    var top = now[at] + (now[at + right] - now[at]) * fx;
                    var low = now[at + below] + (now[at + below + right] - now[at + below]) * fx;
                    var gap = EffectRaster.Noise(x * 0.075f, y * 0.045f - t * 3.2f, t * 0.7f);
                    heat = top + (low - top) * fy - (0.02f + 0.115f * gap * gap) * _k * 72 / reach;
                }
                next[py * width + px] = MathF.Max(heat, 0);
                if (heat > 0.02f) row[px] = _flames[(int)(MathF.Min(heat, 1) * 255)];
            }
        }
        _raster.Stretch(small);
        for (var wanted = Room(5200, 4, 26); _count < wanted;)
        {
            ref var p = ref Spawn();
            (p.X, p.Y, p.VY, p.Phase, p.Size) = (Roll(0, W), H - Roll(0, reach), -Roll(0.9f, 2), Turn(), Roll(1, 1.9f));
        }
        for (var i = 0; i < _count; i++)
        {
            ref var p = ref _p[i];
            p.Phase += 0.14f * _k;
            p.X += MathF.Sin(p.Phase) * 0.6f * _k;
            p.Y += p.VY * _k;
            var climb = (H - p.Y) / reach;
            if (climb > 1) (p.X, p.Y) = (Roll(0, W), H - reach * 0.25f);
            _raster.Glow(p.X, p.Y, p.Size * 2.2f, Ink(0xFFC25A), Math.Clamp(1.1f - climb, 0, 1), core: true);
        }
    }

    // ---- Soap film: the slow swirling pearl colours of a thin film of soap, with bright folds.
    private static readonly uint[] FilmColours = MakeFilm();

    private static uint[] MakeFilm()
    {
        // Pink, gold, mint, sky and violet run into each other again and again, as they do where a film slowly gets thicker.
        uint[] stops = [0xFF9ECF, 0xFFC9A3, 0xFFF0B0, 0xA9F2CF, 0x86D8FF, 0x9AA6FF, 0xD69BFF];
        var table = new uint[256];
        for (var i = 0; i < table.Length; i++)
        {
            var at = i / 256f * stops.Length;
            table[i] = EffectRaster.Mix(stops[(int)at], stops[((int)at + 1) % stops.Length], at - (int)at);
        }
        return table;
    }

    private void Soap()
    {
        var t = _time * 0.012f;
        var small = Small(0.3f);
        for (var py = 0; py < small.Height; py++)
        {
            float y = (py + 0.5f) / small.Scale;
            var row = small.Pixels.AsSpan(py * small.Width, small.Width);
            for (var px = 0; px < row.Length; px++)
            {
                var x = px / small.Scale;
                float swirl = EffectRaster.Noise(x * 0.01f + t * 0.5f, y * 0.018f, t), fold = EffectRaster.Noise(x * 0.011f + swirl * 3.4f, y * 0.022f - swirl * 2.8f - t * 0.6f, t * 0.8f + 17);
                var thick = fold * 3.1f + swirl * 0.9f + y * 0.006f + t * 0.5f;
                var crest = 1 - MathF.Abs(fold * 2 - 1) * 5.5f;    // light caught along the folds
                var shade = 0.5f + 0.5f * FastSin(thick * MathF.Tau * 1.5f + 1);
                var rgb = FilmColours[(int)(thick * 256) & 255];
                row[px] = EffectRaster.Pack(crest > 0 ? EffectRaster.Mix(rgb, 0xFFFFFF, crest * 0.75f) : rgb, 0.36f + 0.2f * shade + (crest > 0 ? crest * 0.3f : 0));
            }
        }
        _raster.Stretch(small);
    }

    // ---- City at night: two rows of buildings with windows that go on and off, tower lights, and cars passing below.
    private static readonly uint[] WindowColours = [0xFFD98A, 0xFFE9B8, 0xFFC46B, 0xBFE3FF];

    private void City()
    {
        if (_back is null) BuildCity();
        _back.AsSpan().CopyTo(_raster.Pixels);
        _next -= _k;
        var flip = _next <= 0;
        if (flip) _next = 5;
        for (var i = _count - 1; i >= 0; i--)
        {
            ref var p = ref _p[i];
            switch (p.Kind)
            {
                case 0:                                            // window
                    if (flip && Dice.Next(260) == 0) p.Life = p.Life > 0 ? 0 : 1;
                    p.Aux += (p.Life - p.Aux) * 0.15f * _k;
                    if (p.Aux > 0.02f) _raster.Box(p.X, p.Y, p.Size, p.Size * 1.25f, p.Rgb, p.Aux * p.Spin);
                    break;
                case 1:                                            // red light on a tower
                    p.Phase += 0.09f * _k;
                    var on = MathF.Pow(0.5f + 0.5f * MathF.Sin(p.Phase), 3);
                    _raster.Glow(p.X, p.Y, 5, 0xFF3B30, on * 0.8f);
                    _raster.Disc(p.X, p.Y, 0.9f, 0xFF6B5E, 0.35f + 0.65f * on);
                    break;
                case 2:                                            // star
                    p.Phase += 0.05f * _k;
                    _raster.Glow(p.X, p.Y, p.Size, Ink(0xE8F0FF), 0.35f + 0.3f * MathF.Sin(p.Phase), core: true);
                    break;
                default:                                           // car: white light ahead, red behind
                    p.X += p.VX * _k;
                    if (p.X > W + 30) p.X = -30; else if (p.X < -30) p.X = W + 30;
                    var ahead = p.VX > 0 ? 1 : -1;
                    _raster.Line(p.X - ahead * 17, p.Y, p.X, p.Y, 0.5f, 1.5f, p.Rgb, 0, p.Rgb, 0.8f);
                    _raster.Glow(p.X, p.Y, 3.4f, p.Rgb, 0.9f, core: true);
                    break;
            }
        }
    }

    private void BuildCity()
    {
        var tall = H > W;
        var most = tall ? MathF.Min(H * 0.6f, 420) : H * 0.86f;
        for (var i = tall ? 26 : Room(2600, 8, 46); i > 0; i--)
        {
            ref var star = ref Spawn();
            (star.Kind, star.X, star.Y, star.Phase, star.Size) = (2, Roll(0, W), Roll(0, tall ? H * 0.6f : H * 0.5f), Turn(), Roll(1.3f, 2.4f));
        }
        _raster.Box(0, H * 0.35f, W, H * 0.65f, 0x5A4CC8, 0, 0xFF8A5C, _light ? 0.4f : 0.3f);          // glow of the streets on the sky
        for (var row = 0; row < 2; row++)
        {
            uint wall = row == 0 ? 0x2C3A66u : 0x111830u, roof = row == 0 ? 0x3B4C80u : 0x1C2646u;
            for (var x = -Roll(2, 12); x < W;)
            {
                float wide = Roll(row == 0 ? 11 : 15, row == 0 ? 24 : 34), high = most * (row == 0 ? Roll(0.5f, 1) : Roll(0.24f, 0.74f)), top = H - high;
                _raster.Box(x, top, wide, high, roof, row == 0 ? 0.8f : 0.95f, wall, row == 0 ? 0.8f : 0.97f);
                var style = Dice.Next(5);
                if (style == 0) _raster.Box(x + wide * 0.25f, top - 4, wide * 0.5f, 4, roof, 0.9f);         // a step on the roof
                else if (style == 1 && high > most * 0.55f)                                                  // a mast with a red light
                {
                    _raster.Box(x + wide / 2 - 0.4f, top - 7, 0.8f, 7, roof, 0.95f);
                    ref var lamp = ref Spawn();
                    (lamp.Kind, lamp.X, lamp.Y, lamp.Phase) = (1, x + wide / 2, top - 7, Turn());
                }
                float pane = row == 0 ? 1.5f : 2, gapX = pane * 2, gapY = pane * 2.4f, inset = (wide - (int)((wide - 2) / gapX) * gapX + gapX - pane) / 2;
                for (var y = top + 3; y < H - 7; y += gapY)
                    for (var wx = x + inset; wx < x + wide - pane - 0.5f && _count < 1500; wx += gapX)
                    {
                        if (Dice.Next(100) >= 62) continue;
                        ref var window = ref Spawn();
                        (window.X, window.Y, window.Size, window.Life, window.Rgb) = (wx, y, pane, Dice.Next(100) < 62 ? 1 : 0, WindowColours[Dice.Next(4)]);
                        (window.Aux, window.Spin) = (window.Life, row == 0 ? Roll(0.3f, 0.6f) : Roll(0.6f, 0.98f));
                    }
                x += wide + (Dice.Next(3) == 0 ? Roll(1, 6) : 0);
            }
            if (row == 0) for (var i = _count - 1; i >= 0; i--) if (_p[i].Kind == 0) _p[i].Layer = 1;       // the far row's windows
        }
        // Far windows behind a near building are hidden: keep only those whose place still shows the far wall.
        for (var i = _count - 1; i >= 0; i--)
        {
            ref var p = ref _p[i];
            if (p.Kind != 0 || p.Layer == 0) continue;
            int px = (int)((p.X + p.Size / 2) * _raster.Scale), py = (int)((p.Y + p.Size / 2) * _raster.Scale);
            if ((uint)px >= (uint)_raster.Width || (uint)py >= (uint)_raster.Height || (_raster.Pixels[py * _raster.Width + px] >> 24) > 240) Remove(i);
        }
        _raster.Box(0, H - 5, W, 5, 0x0A0E1C, 0.95f);              // the street
        for (var i = (int)Math.Clamp(W / 60, 2, 26); i > 0; i--)
        {
            ref var car = ref Spawn();
            var right = i % 2 == 0;
            (car.Kind, car.X, car.Y, car.VX, car.Rgb) = (3, Roll(0, W), H - (right ? 1.7f : 3.6f), Roll(1.3f, 2.8f) * (right ? 1 : -1), right ? 0xFF4A3Du : 0xFFF2CCu);
        }
        _back = [.. _raster.Pixels];
    }

    // ---- Paper planes: gliding, now and then looping the loop, each drawing a dotted line behind it.
    private static readonly Vector2[] PlaneFarWing = [new(12, 0), new(-6.5f, 1.2f), new(-9.5f, 6.6f)];
    private static readonly Vector2[] PlaneKeel = [new(12, 0), new(-5, -0.6f), new(-7.5f, 4.4f), new(-3.4f, 1.6f)];
    private static readonly Vector2[] PlaneNearWing = [new(12, 0), new(-10.5f, -7.4f), new(-5.4f, -0.4f)];
    private static readonly uint[] PlaneColours = [0xFFFFFF, 0xFFE27A, 0x8FD8FF, 0xFFA3B8, 0xB9F2B0];

    private void Planes()
    {
        const int Marks = 26;                                      // points kept of each plane's path
        var tall = H > W;
        float along = tall ? H : W, across = tall ? W : H;
        var planes = (int)Math.Clamp(along / 190, 2, 8);
        var path = Buffer(planes * Marks * 2);
        while (_count < planes)
        {
            ref var p = ref Spawn();
            var at = (_count - Roll(0.2f, 0.8f)) * along / planes;
            (p.X, p.Y) = tall ? (Roll(W * 0.3f, W * 0.7f), at) : (at, Roll(H * 0.3f, H * 0.7f));
            (p.Size, p.Phase, p.Spin, p.VX) = (Roll(0.72f, 1.05f), Turn(), Roll(0.02f, 0.035f), Roll(1.5f, 2.4f));
            (p.Layer, p.Kind, p.Rgb) = (0, _count % 3 == 0 ? -1 : 1, Ink(PlaneColours[(_count - 1) % 5]));
            p.Aux = Heading(p);
            for (var m = 0; m < Marks; m++) (path[((_count - 1) * Marks + m) * 2], path[((_count - 1) * Marks + m) * 2 + 1]) = (p.X, p.Y);
        }
        var trail = Ink(0xDCE9FF);
        for (var i = 0; i < planes; i++)
        {
            ref var p = ref _p[i];
            p.Phase += p.Spin * _k;
            if (p.Life > 0)                                        // in a loop
            {
                var turn = MathF.Min(p.Life, 0.19f * _k);
                p.Life -= turn;
                p.Aux -= turn * p.Kind;
                if (p.Life <= 0) p.Aux += MathF.Tau * p.Kind;
            }
            else
            {
                p.Aux += (Heading(p) - p.Aux) * 0.09f * _k;
                var room = tall ? p.X > W * 0.3f && p.X < W * 0.7f : p.Y > H * 0.55f;
                if (room && p.X > 30 && p.X < W - 30 && across > 48 && Dice.Next(130) == 0) p.Life = MathF.Tau;
            }
            var speed = p.VX * (1 + 0.25f * MathF.Sin(p.Aux));     // faster downhill
            p.X += MathF.Cos(p.Aux) * speed * _k;
            p.Y += MathF.Sin(p.Aux) * speed * _k;
            var jumped = true;
            const float Out = 70;
            if (!tall && p.X > W + Out) (p.X, p.Y) = (-20, Roll(H * 0.25f, H * 0.75f));
            else if (!tall && p.X < -Out) (p.X, p.Y) = (W + 20, Roll(H * 0.25f, H * 0.75f));
            else if (tall && p.Y > H + Out) (p.X, p.Y) = (Roll(W * 0.3f, W * 0.7f), -20);
            else if (tall && p.Y < -Out) (p.X, p.Y) = (Roll(W * 0.3f, W * 0.7f), H + 20);
            else jumped = false;
            var marks = path.AsSpan(i * Marks * 2, Marks * 2);
            if (jumped) for (var m = 0; m < Marks; m++) (marks[m * 2], marks[m * 2 + 1]) = (p.X, p.Y);
            else if (Vector2.DistanceSquared(new(p.X, p.Y), new(marks[0], marks[1])) > 9)
            {
                marks[..^2].CopyTo(marks[2..]);
                (marks[0], marks[1]) = (p.X, p.Y);
                p.Layer ^= 1;
            }
            for (var m = 2 + p.Layer; m + 1 < Marks; m += 2)       // dashes that stay where they were drawn
            {
                var fade = (1 - m / (float)Marks) * 0.75f;
                _raster.Line(marks[m * 2], marks[m * 2 + 1], marks[m * 2 + 2], marks[m * 2 + 3], 1.1f, 1.1f, trail, fade, trail, fade);
            }
            var upright = tall || p.Kind > 0 ? 1 : -1;              // the keel stays below
            var roll = p.Size * upright * (0.82f + 0.18f * MathF.Sin(p.Phase * 2.3f));
            uint shade = EffectRaster.Mix(p.Rgb, 0x1B2A4A, 0.38f), dark = EffectRaster.Mix(p.Rgb, 0x1B2A4A, 0.62f);
            Shape(PlaneFarWing, p.X, p.Y, p.Aux, p.Size, roll, shade, 0.97f, shade, 0.97f);
            Shape(PlaneKeel, p.X, p.Y, p.Aux, p.Size, roll, dark, 0.97f, dark, 0.97f);
            Shape(PlaneNearWing, p.X, p.Y, p.Aux, p.Size, roll, p.Rgb, 1, EffectRaster.Mix(p.Rgb, 0x1B2A4A, 0.08f), 1);
        }

        float Heading(in Particle p)
        {
            var middle = tall ? (W / 2 - p.X) / W : (H * 0.52f - p.Y) / H;
            var lean = MathF.Sin(p.Phase) * 0.34f + MathF.Sin(p.Phase * 2.7f) * 0.1f + middle * 1.2f;
            if (tall) return p.Kind * MathF.PI / 2 - p.Kind * lean;
            return p.Kind > 0 ? lean : -MathF.PI - lean;
        }
    }
}
