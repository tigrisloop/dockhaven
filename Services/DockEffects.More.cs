using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Dockhaven.Services;

/// <summary>
/// Ten more soft animations for the dock's background: aurora, sakura petals, autumn leaves, embers, an equalizer, matrix rain, waves,
/// sparkles, mist and paper lanterns. Like the older ones they are plain vector shapes, never take a click, and stop when switched off.
/// </summary>
internal sealed partial class DockParticleEffect
{
    private void StepMore()
    {
        switch (_kind)
        {
            case "aurora": Aurora(); break;
            case "sakura": Petals(sakura: true); break;
            case "leaves": Petals(sakura: false); break;
            case "embers": Embers(); break;
            case "equalizer": Equalizer(); break;
            case "matrix": Matrix(); break;
            case "waves": Waves(); break;
            case "sparkles": Sparkles(); break;
            case "mist": Mist(); break;
            case "lanterns": Lanterns(); break;
        }
    }

    private static Brush Ribbon(Color colour)
    {
        // Clear at the sides and at the top and bottom of the band: a soft ribbon of light.
        var brush = new RadialGradientBrush { GradientOrigin = new Point(0.5, 0.5), Center = new Point(0.5, 0.5), RadiusX = 0.5, RadiusY = 0.5 };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(150, colour.R, colour.G, colour.B), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(70, colour.R, colour.G, colour.B), 0.55));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, colour.R, colour.G, colour.B), 1));
        brush.Freeze();
        return brush;
    }

    // ---- Aurora: wide soft bands of green, teal and violet that sway and breathe across the dock.
    private static readonly Brush[] AuroraBrushes = [Ribbon(Color.FromRgb(70, 255, 170)), Ribbon(Color.FromRgb(60, 200, 255)), Ribbon(Color.FromRgb(170, 110, 255)), Ribbon(Color.FromRgb(90, 255, 210))];

    private void Aurora()
    {
        if (_particles.Count == 0)
            for (var i = 0; i < AuroraBrushes.Length; i++)
            {
                var band = Spawn(new Ellipse { Fill = AuroraBrushes[i], RenderTransformOrigin = new Point(0.5, 0.5) });
                band.Phase = i * 1.6;
                band.Spin = 0.012 + Dice.NextDouble() * 0.012;
                band.Aux = 0.15 + i * 0.23;   // resting place across the width
                band.Layer = i;
            }
        foreach (var band in _particles)
        {
            band.Phase += band.Spin;
            var shape = (Ellipse)band.Visual;
            shape.Width = W * (0.55 + 0.12 * Math.Sin(band.Phase * 1.7));
            shape.Height = Math.Max(10, H * (0.9 + 0.35 * Math.Sin(band.Phase * 2.3 + band.Layer)));
            band.X = (band.Aux + 0.1 * Math.Sin(band.Phase)) * W - shape.Width / 2;
            band.Y = H * (0.15 + 0.1 * Math.Sin(band.Phase * 1.3)) - shape.Height / 2 + H * 0.3;
            shape.RenderTransform = new RotateTransform(Math.Sin(band.Phase * 0.9) * 7);
            shape.Opacity = 0.55 + 0.4 * (0.5 + 0.5 * Math.Sin(band.Phase * 2.1 + band.Layer * 1.3));
            Place(band);
        }
    }

    // ---- Sakura and autumn leaves: petals and leaves that tumble and sway on their way down.
    private static readonly Geometry PetalShape = Geometry.Parse("M0,0 C4,-5 10,-3 9,3 C8,8 2,9 0,5 C-2,9 -7,8 -8,3 C-9,-3 -4,-5 0,0 Z");
    private static readonly Geometry LeafShape = Geometry.Parse("M0,-8 C7,-6 9,2 0,9 C-9,2 -7,-6 0,-8 Z M0,-8 L0,9");
    private static readonly Color[] Sakura = [Color.FromRgb(255, 196, 214), Color.FromRgb(255, 170, 200), Color.FromRgb(255, 222, 232), Color.FromRgb(250, 150, 185)];
    private static readonly Color[] Autumn = [Color.FromRgb(232, 117, 36), Color.FromRgb(204, 74, 28), Color.FromRgb(240, 168, 40), Color.FromRgb(168, 92, 40)];

    private void Petals(bool sakura)
    {
        Wind();
        var wanted = (int)Math.Clamp(W / 32, 10, 30);
        var palette = sakura ? Sakura : Autumn;
        while (_particles.Count < wanted)
        {
            var colour = palette[Dice.Next(palette.Length)];
            var size = 0.8 + Dice.NextDouble() * 0.7;
            var shape = new Path
            {
                Data = sakura ? PetalShape : LeafShape, Fill = Frozen(colour), RenderTransformOrigin = new Point(0, 0),
                Stroke = sakura ? null : Frozen(Color.FromArgb(120, 90, 40, 10)), StrokeThickness = 0.6, Opacity = 0
            };
            var particle = Spawn(shape);
            particle.X = Dice.NextDouble() * W;
            particle.Y = -Dice.NextDouble() * H;
            particle.VY = (sakura ? 0.55 : 0.8) + Dice.NextDouble() * 0.5;
            particle.Phase = Dice.NextDouble() * 6.28;
            particle.Spin = 0.05 + Dice.NextDouble() * 0.07;
            particle.Aux = Dice.NextDouble() * 360;
            particle.VX = (Dice.NextDouble() - 0.5) * 2.4;
            particle.Layer = (int)(size * 100);
        }
        foreach (var particle in _particles)
        {
            particle.Phase += particle.Spin;
            particle.Aux += particle.VX + Math.Sin(particle.Phase) * 1.6;
            particle.Y += particle.VY;
            particle.X += Math.Sin(particle.Phase * 0.8) * (sakura ? 0.8 : 0.6) + _wind * 0.6;
            var size = particle.Layer / 100.0;
            // Tumbling: the shape turns partly edge-on and back as it spins.
            var flip = 0.45 + 0.55 * Math.Abs(Math.Cos(particle.Phase * 1.3));
            particle.Visual.RenderTransform = new TransformGroup { Children = [new ScaleTransform(size, size * flip), new RotateTransform(particle.Aux)] };
            particle.Visual.Opacity = Math.Clamp(Math.Min(1, (particle.Y + 8) / 24) * (particle.Y > H * 0.85 ? Math.Max(0, 1 - (particle.Y - H * 0.85) / (H * 0.2)) : 1) * (0.55 + 0.4 * flip), 0, 1);
            if (particle.Y > H + 6 || particle.X < -20 || particle.X > W + 20) { particle.Y = -10; particle.X = Dice.NextDouble() * W; }
            Place(particle);
        }
    }

    // ---- Embers: sparks rising from the bottom, glowing orange to red, swaying and fading as they climb.
    private static readonly Brush[] EmberBrushes = [Glow(Color.FromArgb(255, 255, 190, 80), 0.5), Glow(Color.FromArgb(255, 255, 130, 40), 0.5), Glow(Color.FromArgb(255, 255, 80, 40), 0.5)];

    private void Embers()
    {
        var wanted = (int)Math.Clamp(W / 26, 14, 44);
        while (_particles.Count < wanted)
        {
            var size = 3 + Dice.NextDouble() * 6;
            var particle = Spawn(new Ellipse { Width = size, Height = size, Fill = EmberBrushes[Dice.Next(EmberBrushes.Length)] });
            particle.X = Dice.NextDouble() * W;
            particle.Y = H * (0.4 + Dice.NextDouble() * 0.7);
            particle.VY = -(0.35 + Dice.NextDouble() * 0.7);
            particle.Phase = Dice.NextDouble() * 6.28;
            particle.Spin = 0.05 + Dice.NextDouble() * 0.08;
            particle.Life = 0.6 + Dice.NextDouble() * 0.4;
        }
        foreach (var particle in _particles)
        {
            particle.Phase += particle.Spin;
            particle.Y += particle.VY;
            particle.X += Math.Sin(particle.Phase) * 0.55;
            var height = Math.Clamp(1 - particle.Y / H, 0, 1);       // 0 at the bottom, 1 at the top
            particle.Visual.Opacity = Math.Clamp(Math.Min(1, (H - particle.Y) / 10) * (1 - Math.Pow(height, 1.6)) * (0.65 + 0.35 * Math.Sin(particle.Phase * 3)) * particle.Life + 0.05, 0, 1);
            if (particle.Y < -8) { particle.Y = H + 4; particle.X = Dice.NextDouble() * W; }
            Place(particle);
        }
    }

    // ---- Equalizer: slim bars along the bottom that dance like music, with a bright cap on each.
    private static readonly Brush BarBrush = EqualizerFill();

    private static Brush EqualizerFill()
    {
        var brush = new LinearGradientBrush(
            [new GradientStop(Color.FromArgb(230, 120, 255, 200), 0), new GradientStop(Color.FromArgb(200, 90, 170, 255), 0.55), new GradientStop(Color.FromArgb(60, 150, 100, 255), 1)],
            new Point(0.5, 0), new Point(0.5, 1));
        brush.Freeze();
        return brush;
    }

    private void Equalizer()
    {
        var bars = (int)Math.Clamp(W / 9, 16, 90);
        if (_particles.Count != bars)
        {
            Children.Clear();
            _particles.Clear();
            for (var i = 0; i < bars; i++)
            {
                var bar = Spawn(new Rectangle { Width = 4, Fill = BarBrush, RadiusX = 2, RadiusY = 2 });
                bar.Phase = Dice.NextDouble() * 6.28;
                bar.Spin = 0.07 + Dice.NextDouble() * 0.12;
                bar.Aux = 0.4 + Dice.NextDouble() * 0.6;
                bar.X = (i + 0.5) * W / bars - 2;
            }
        }
        foreach (var bar in _particles)
        {
            bar.Phase += bar.Spin;
            // Two waves and a slow swell make a pattern that does not repeat.
            var level = Math.Clamp(0.5 + 0.28 * Math.Sin(bar.Phase) + 0.2 * Math.Sin(bar.Phase * 2.7 + bar.Aux * 5) + 0.12 * Math.Sin(_windT * 2 + bar.X * 0.02), 0.08, 1);
            var height = Math.Max(3, H * 0.9 * level * bar.Aux);
            var rectangle = (Rectangle)bar.Visual;
            rectangle.Height = height;
            bar.Y = H - height;
            Place(bar);
        }
        _windT += 0.02;
    }

    // ---- Matrix: falling columns of green characters with a bright head and a fading trail.
    private const string MatrixGlyphs = "01アイウエオカキクケコサシスセソ<>=+*";
    private static readonly Brush MatrixHead = Frozen(Color.FromRgb(214, 255, 224)), MatrixBody = Frozen(Color.FromRgb(60, 220, 110));

    private void Matrix()
    {
        const double Cell = 11;
        var columns = (int)Math.Clamp(W / 14, 10, 80);
        while (_particles.Count(p => p.Kind == 0) < columns)
        {
            var column = Spawn(new Canvas { Width = Cell, Height = H });
            column.Kind = 0;
            column.X = Dice.NextDouble() * W;
            column.Y = -Dice.NextDouble() * H;
            column.VY = 1.2 + Dice.NextDouble() * 2.4;
            column.Life = 5 + Dice.Next(7);                 // trail length in characters
            column.Aux = 0;
        }
        foreach (var column in _particles)
        {
            column.Y += column.VY;
            var panel = (Canvas)column.Visual;
            panel.Height = H;
            // A new character each time the head moves down one cell.
            column.Aux += column.VY;
            if (column.Aux >= Cell)
            {
                column.Aux = 0;
                foreach (UIElement old in panel.Children) old.Opacity *= 0.72;
                for (var i = panel.Children.Count - 1; i >= 0; i--) if (panel.Children[i].Opacity < 0.08) panel.Children.RemoveAt(i);
                var glyph = new TextBlock { Text = MatrixGlyphs[Dice.Next(MatrixGlyphs.Length)].ToString(), FontFamily = new FontFamily("Consolas"), FontSize = 11, Foreground = MatrixHead };
                SetLeft(glyph, 0);
                SetTop(glyph, column.Y);
                foreach (UIElement old in panel.Children) if (old is TextBlock text) text.Foreground = MatrixBody;
                panel.Children.Add(glyph);
            }
            panel.Opacity = 0.85;
            if (column.Y > H + 8)
            {
                panel.Children.Clear();
                column.Y = -Dice.NextDouble() * H * 0.5;
                column.X = Dice.NextDouble() * W;
                column.VY = 1.2 + Dice.NextDouble() * 2.4;
            }
            SetLeft(panel, column.X);
            SetTop(panel, 0);
        }
    }

    // ---- Waves: layered translucent sine waves along the bottom, rolling at different speeds.
    private static readonly Brush[] WaveBrushes = [Frozen(Color.FromArgb(70, 80, 170, 255)), Frozen(Color.FromArgb(80, 60, 200, 230)), Frozen(Color.FromArgb(95, 120, 150, 255))];

    private void Waves()
    {
        if (_particles.Count == 0)
            for (var i = 0; i < WaveBrushes.Length; i++)
            {
                var wave = Spawn(new Polygon { Fill = WaveBrushes[i] });
                wave.Layer = i;
                wave.Phase = i * 2.1;
                wave.Spin = 0.035 + i * 0.02;
            }
        foreach (var wave in _particles)
        {
            wave.Phase += wave.Spin;
            var polygon = (Polygon)wave.Visual;
            var points = new PointCollection();
            var steps = (int)Math.Clamp(W / 12, 16, 120);
            var amplitude = H * (0.16 - wave.Layer * 0.03);
            var baseline = H * (0.58 + wave.Layer * 0.12);
            for (var i = 0; i <= steps; i++)
            {
                var x = W * i / steps;
                points.Add(new Point(x, baseline + Math.Sin(x / W * Math.PI * (3 + wave.Layer) + wave.Phase) * amplitude + Math.Sin(x / W * Math.PI * 7 - wave.Phase * 1.4) * amplitude * 0.3));
            }
            points.Add(new Point(W, H));
            points.Add(new Point(0, H));
            polygon.Points = points;
        }
    }

    // ---- Sparkles: four-point glints that flash and fade in place, like glitter.
    private static readonly Geometry GlintShape = Geometry.Parse("M0,-8 C1,-2 2,-1 8,0 C2,1 1,2 0,8 C-1,2 -2,1 -8,0 C-2,-1 -1,-2 0,-8 Z");
    private static readonly Brush[] GlintBrushes = [Frozen(Color.FromRgb(255, 255, 255)), Frozen(Color.FromRgb(255, 240, 190)), Frozen(Color.FromRgb(200, 230, 255))];

    private void Sparkles()
    {
        var wanted = (int)Math.Clamp(W / 40, 10, 34);
        while (_particles.Count < wanted)
        {
            var glint = Spawn(new Path { Data = GlintShape, Fill = GlintBrushes[Dice.Next(GlintBrushes.Length)], RenderTransformOrigin = new Point(0, 0), Opacity = 0 });
            glint.X = Dice.NextDouble() * W;
            glint.Y = Dice.NextDouble() * H;
            glint.Phase = Dice.NextDouble() * 6.28;
            glint.Spin = 0.05 + Dice.NextDouble() * 0.09;
            glint.Aux = 0.5 + Dice.NextDouble() * 0.9;
        }
        foreach (var glint in _particles)
        {
            glint.Phase += glint.Spin;
            var flash = Math.Pow(Math.Max(0, Math.Sin(glint.Phase)), 6);      // mostly dark, a short bright flash
            var size = glint.Aux * (0.3 + 0.9 * flash);
            glint.Visual.RenderTransform = new TransformGroup { Children = [new ScaleTransform(size, size), new RotateTransform(flash * 25)] };
            glint.Visual.Opacity = flash;
            if (glint.Phase > 6.28 * 3 && flash < 0.01) { glint.Phase = 0; glint.X = Dice.NextDouble() * W; glint.Y = Dice.NextDouble() * H; }
            Place(glint);
        }
    }

    // ---- Mist: slow, wide patches of fog that drift sideways and thicken and thin.
    private static readonly Brush MistBrush = Glow(Color.FromArgb(120, 225, 235, 250), 0.6);

    private void Mist()
    {
        var wanted = (int)Math.Clamp(W / 130, 4, 12);
        while (_particles.Count < wanted)
        {
            var patch = Spawn(new Ellipse { Fill = MistBrush });
            patch.X = Dice.NextDouble() * W;
            patch.Aux = 0.5 + Dice.NextDouble() * 0.9;
            patch.VX = (Dice.NextDouble() < 0.5 ? -1 : 1) * (0.12 + Dice.NextDouble() * 0.22);
            patch.Phase = Dice.NextDouble() * 6.28;
            patch.Spin = 0.01 + Dice.NextDouble() * 0.015;
            patch.Y = H * (Dice.NextDouble() * 0.6);
        }
        foreach (var patch in _particles)
        {
            patch.Phase += patch.Spin;
            var shape = (Ellipse)patch.Visual;
            shape.Width = Math.Max(30, 150 * patch.Aux + 40 * Math.Sin(patch.Phase));
            shape.Height = Math.Max(14, H * 0.9 * patch.Aux);
            patch.X += patch.VX;
            if (patch.X < -shape.Width) patch.X = W;
            else if (patch.X > W) patch.X = -shape.Width;
            patch.Visual.Opacity = 0.4 + 0.45 * (0.5 + 0.5 * Math.Sin(patch.Phase * 1.7));
            Place(patch);
        }
    }

    // ---- Lanterns: warm paper lanterns that glow and float slowly upward.
    private static readonly Brush LanternBody = LanternFill(), LanternGlow = Glow(Color.FromArgb(150, 255, 190, 90), 0.45);

    private static Brush LanternFill()
    {
        var brush = new LinearGradientBrush(
            [new GradientStop(Color.FromRgb(255, 214, 120), 0), new GradientStop(Color.FromRgb(240, 130, 50), 0.6), new GradientStop(Color.FromRgb(200, 80, 40), 1)],
            new Point(0.5, 0), new Point(0.5, 1));
        brush.Freeze();
        return brush;
    }

    private void Lanterns()
    {
        var wanted = (int)Math.Clamp(W / 90, 5, 16);
        while (_particles.Count < wanted)
        {
            var size = 9 + Dice.NextDouble() * 7;
            var lantern = new Grid { Width = size * 2.6, Height = size * 2.6, RenderTransformOrigin = new Point(0.5, 0.5) };
            lantern.Children.Add(new Ellipse { Fill = LanternGlow });
            lantern.Children.Add(new Border { Width = size, Height = size * 1.25, CornerRadius = new CornerRadius(size * 0.45, size * 0.45, size * 0.3, size * 0.3), Background = LanternBody });
            var particle = Spawn(lantern);
            particle.X = Dice.NextDouble() * W;
            particle.Y = H * (0.3 + Dice.NextDouble() * 0.8);
            particle.VY = -(0.18 + Dice.NextDouble() * 0.28);
            particle.Phase = Dice.NextDouble() * 6.28;
            particle.Spin = 0.02 + Dice.NextDouble() * 0.025;
        }
        foreach (var lantern in _particles)
        {
            lantern.Phase += lantern.Spin;
            lantern.Y += lantern.VY;
            lantern.X += Math.Sin(lantern.Phase) * 0.35;
            var fadeIn = Math.Min(1, (H - lantern.Y) / 14);
            var fadeOut = Math.Min(1, (lantern.Y + 30) / 40);
            lantern.Visual.Opacity = Math.Clamp(fadeIn * fadeOut * (0.8 + 0.2 * Math.Sin(lantern.Phase * 5)), 0, 1);   // the flame flickers
            lantern.Visual.RenderTransform = new RotateTransform(Math.Sin(lantern.Phase * 1.3) * 6);
            if (lantern.Y < -40) { lantern.Y = H + 6; lantern.X = Dice.NextDouble() * W; }
            Place(lantern);
        }
    }
}
