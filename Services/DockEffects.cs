using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Dockhaven.Services;

/// <summary>
/// Soft background animations drawn inside the dock (like ExtraDock's "Effects"): snow, rain, confetti, fireflies,
/// stars, fireworks and a small pet that walks along the dock. They never take clicks and stop when switched off.
/// </summary>
public sealed class EffectsLayer : Grid
{
    internal static readonly string[] Kinds = ["snow", "fireworks", "rays", "rain", "confetti", "fireflies", "stars", "bubbles", "comets", "pet"];
    private readonly Dictionary<string, DockParticleEffect> _layers = [];

    public EffectsLayer() => IsHitTestVisible = false;

    internal static IEnumerable<string> ReadKinds(string? value) => Kinds.Intersect((value ?? "").Split(','));

    internal static string SaveKinds(IEnumerable<string> kinds)
    {
        var value = string.Join(',', Kinds.Intersect(kinds));
        return value.Length > 0 ? value : "off";
    }

    public void SetKind(string? value, bool allowed)
    {
        // Without animation (Windows reduced motion, battery saver, full screen, hidden dock) only the cat stays, as a still pose.
        var active = ReadKinds(value).Where(name => allowed || (name == "pet" && !SystemParameters.HighContrast)).ToHashSet();
        foreach (var name in _layers.Keys.Except(active).ToArray())
        {
            var layer = _layers[name];
            layer.SetKind("off");
            Children.Remove(layer);
            _layers.Remove(name);
        }
        foreach (var name in active)
        {
            if (!_layers.TryGetValue(name, out var layer))
            {
                layer = new DockParticleEffect();
                _layers.Add(name, layer);
                Children.Add(layer);
                layer.SetKind(name);
            }
            layer.Still = !allowed;
        }
    }
}

internal sealed class DockParticleEffect : Canvas
{
    private sealed class Particle
    {
        public required UIElement Visual { get; init; }
        public double X, Y, VX, VY, Life, Phase, Spin;
        public int Layer, Kind;
        public double Aux;
        public bool Splash;
    }

    private static readonly Random Dice = new();
    private static readonly Color[] Party = [Color.FromRgb(255, 95, 87), Color.FromRgb(255, 189, 46), Color.FromRgb(40, 200, 64), Color.FromRgb(10, 132, 255), Color.FromRgb(191, 90, 242), Color.FromRgb(255, 55, 95)];

    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly List<Particle> _particles = [];
    private string _kind = "off";
    private double _nextBurst;
    private DockCat? _pet;
    private CatBrain? _brain;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private bool _still, _locked;

    public DockParticleEffect()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        _timer.Tick += (_, _) => Step();
        IsVisibleChanged += (_, _) => Update();
        SizeChanged += (_, _) => { if (_kind == "pet") Update(); };
        Unloaded += (_, _) => ReleasePet();
    }

    /// <summary>True when the layer must not animate: the cat then shows a single still pose.</summary>
    internal bool Still
    {
        get => _still;
        set
        {
            if (_still == value) return;
            _still = value;
            Update();
        }
    }

    /// <summary>Switches the effect ("off" and unknown names stop it).</summary>
    internal void SetKind(string kind)
    {
        _kind = kind;
        Children.Clear();
        _particles.Clear();
        ReleasePet();
        _nextBurst = 0;
        Update();
    }

    private void Update()
    {
        if (_kind == "off" || !IsVisible || _locked) { _timer.Stop(); return; }
        if (_kind != "pet") { _timer.Start(); return; }
        Step(); // draws the cat once (a still pose needs nothing more) and sets the rate it wants
        if (_brain?.TickMilliseconds is null or 0) _timer.Stop();
        else _timer.Start();
    }

    private void ReleasePet()
    {
        if (_pet is null) return;
        Children.Remove(_pet.View);
        _pet = null;
        _brain = null;
        CatOptions.Reacted -= OnCatEvent;
        CatOptions.Changed -= OnCatOptions;
        Microsoft.Win32.SystemEvents.SessionSwitch -= OnSession;
    }

    private void OnCatEvent(CatEvent kind) => _brain?.Notify(kind, _clock.Elapsed.TotalSeconds);

    private void OnCatOptions()
    {
        if (_pet is null) return;
        _pet.SetCoat(CatOptions.Coat);
        Update();
    }

    private void OnSession(object? sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        var lockedNow = e.Reason is Microsoft.Win32.SessionSwitchReason.SessionLock or Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect
            or Microsoft.Win32.SessionSwitchReason.RemoteDisconnect;
        var unlocked = e.Reason is Microsoft.Win32.SessionSwitchReason.SessionUnlock or Microsoft.Win32.SessionSwitchReason.ConsoleConnect
            or Microsoft.Win32.SessionSwitchReason.RemoteConnect;
        if (!lockedNow && !unlocked) return;
        Dispatcher.BeginInvoke(() => { _locked = lockedNow; Update(); });
    }

    private double W => Math.Max(ActualWidth, 1);
    private double H => Math.Max(ActualHeight, 1);

    private void Step()
    {
        if (ActualWidth < 20 || ActualHeight < 10) return;
        switch (_kind)
        {
            case "snow": Snow(); break;
            case "rain": Rain(); break;
            case "confetti": Confetti(); break;
            case "fireflies": Fireflies(); break;
            case "stars": Stars(); break;
            case "fireworks": Fireworks(); break;
            case "rays": Rays(); break;
            case "bubbles": Drift(false); break;
            case "comets": Drift(true); break;
            case "pet": Pet(); break;
        }
    }

    private Particle Spawn(UIElement visual)
    {
        var particle = new Particle { Visual = visual };
        Children.Add(visual);
        _particles.Add(particle);
        return particle;
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    // ---- Rain: slanted, tapered streaks in three depth layers, with ripples and tiny droplets where they land.
    private const double RainAngle = 12;                       // degrees from vertical (a light wind)
    private static readonly double RainSlant = Math.Tan(RainAngle * Math.PI / 180);
    private static readonly Brush[] RainBrushes = [RainBrush(70), RainBrush(120), RainBrush(190)];
    private static readonly Brush RippleBrush = Frozen(Color.FromArgb(150, 190, 225, 255));
    private static readonly Brush DropletBrush = Frozen(Color.FromArgb(210, 200, 230, 255));

    private static Brush RainBrush(byte alpha)
    {
        // Transparent at the top, brightest at the head: the streak looks like a blurred moving drop.
        var brush = new LinearGradientBrush(
            [new GradientStop(Color.FromArgb(0, 170, 210, 255), 0), new GradientStop(Color.FromArgb(alpha, 190, 225, 255), 1)],
            new Point(0.5, 0), new Point(0.5, 1));
        brush.Freeze();
        return brush;
    }

    private void Rain()
    {
        var wanted = (int)Math.Clamp(W / 11, 24, 90);
        var streaks = _particles.Count(p => !p.Splash);
        for (; streaks < wanted; streaks++)
        {
            var layer = Dice.Next(3); // 0 far, 1 middle, 2 near
            var length = 9 + layer * 8 + Dice.NextDouble() * 8;
            var streak = new Rectangle
            {
                Width = 0.8 + layer * 0.55, Height = length, Fill = RainBrushes[layer], RadiusX = 1, RadiusY = 1,
                RenderTransformOrigin = new Point(0.5, 0), RenderTransform = new RotateTransform(HeadAngle(-RainSlant, 1))
            };
            var particle = Spawn(streak);
            particle.Layer = layer;
            particle.X = Dice.NextDouble() * (W + H * RainSlant) - H * RainSlant;
            particle.Y = Dice.NextDouble() * H;
            particle.VY = 5.5 + layer * 3.2 + Dice.NextDouble() * 2;   // nearer drops fall faster
            particle.Life = H * (0.78 + Dice.NextDouble() * 0.2);        // how far down this one lands (farther drops land higher)
            particle.Life = layer == 0 ? H * (0.55 + Dice.NextDouble() * 0.25) : particle.Life;
        }
        for (var i = _particles.Count - 1; i >= 0; i--)
        {
            var particle = _particles[i];
            if (particle.Splash)
            {
                if (!StepSplash(particle)) { Children.Remove(particle.Visual); _particles.RemoveAt(i); }
                continue;
            }
            particle.Y += particle.VY;
            particle.X -= particle.VY * RainSlant;
            if (particle.Y >= particle.Life)
            {
                if (particle.Layer > 0 && _particles.Count < 160) Splash(particle.X - (particle.Life - particle.Y) * RainSlant, particle.Life, particle.Layer);
                particle.Y = -particle.Visual.RenderSize.Height - Dice.NextDouble() * 30;
                particle.X = Dice.NextDouble() * (W + H * RainSlant);
                continue;
            }
            Place(particle);
        }
    }

    private void Splash(double x, double y, int layer)
    {
        var ripple = new Ellipse { Width = 3, Height = 1, Stroke = RippleBrush, StrokeThickness = 0.8, RenderTransformOrigin = new Point(0.5, 0.5) };
        var ring = Spawn(ripple);
        ring.Splash = true; ring.Kind = 0; ring.X = x; ring.Y = y; ring.Life = 1; ring.Phase = 5 + layer * 3;
        for (var d = 0; d < 2 + layer; d++)
        {
            var droplet = Spawn(new Ellipse { Width = 1.6, Height = 1.6, Fill = DropletBrush });
            droplet.Splash = true; droplet.Kind = 1; droplet.X = x; droplet.Y = y;
            droplet.VX = (Dice.NextDouble() - 0.5) * (1.4 + layer * 0.5);
            droplet.VY = -(1.0 + Dice.NextDouble() * (1.2 + layer * 0.5));
            droplet.Life = 1;
        }
    }

    /// <summary>Moves one ripple or droplet; false when it has faded away.</summary>
    private bool StepSplash(Particle particle)
    {
        particle.Life -= particle.Kind == 0 ? 0.07 : 0.06;
        if (particle.Life <= 0) return false;
        if (particle.Kind == 0)
        {
            var grow = 1 - particle.Life;                       // 0 to 1
            var width = 3 + grow * particle.Phase * 2;
            var ellipse = (Ellipse)particle.Visual;
            ellipse.Width = width;
            ellipse.Height = Math.Max(1, width * 0.3);          // seen from the side, so the ring is flat
            SetLeft(ellipse, particle.X - width / 2);
            SetTop(ellipse, particle.Y - ellipse.Height / 2);
        }
        else
        {
            particle.X += particle.VX;
            particle.Y += particle.VY;
            particle.VY += 0.28;                                // gravity pulls the droplet back down
            Place(particle);
        }
        particle.Visual.Opacity = Math.Min(1, particle.Life * 1.4);
        return true;
    }

    // ---- Shared helpers for the effects below.
    private double _windT, _wind;

    /// <summary>A gentle wind that changes slowly (-1 to 1): flakes, confetti and fireworks smoke lean with it.</summary>
    private void Wind()
    {
        _windT += 0.018;
        _wind = Math.Sin(_windT) * 0.6 + Math.Sin(_windT * 0.37 + 1.3) * 0.4;
    }

    /// <summary>A soft round glow: bright in the middle, fading to nothing at the edge.</summary>
    private static Brush Glow(Color core, double halo = 0.4)
    {
        var brush = new RadialGradientBrush();
        brush.GradientStops.Add(new GradientStop(core, 0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(core.A * halo), core.R, core.G, core.B), 0.45));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, core.R, core.G, core.B), 1));
        brush.Freeze();
        return brush;
    }

    /// <summary>A streak that is clear at the top and bright at the bottom: the moving head with its fading tail.</summary>
    private static Brush Tail(Color head)
    {
        var brush = new LinearGradientBrush(
            [new GradientStop(Color.FromArgb(0, head.R, head.G, head.B), 0), new GradientStop(head, 1)], new Point(0.5, 0), new Point(0.5, 1));
        brush.Freeze();
        return brush;
    }

    /// <summary>Turns a streak (tail up, head down) so that its head leads in the direction of travel.</summary>
    private static double HeadAngle(double vx, double vy) => Math.Atan2(-vx, vy) * 180 / Math.PI;

    private void Remove(int index)
    {
        Children.Remove(_particles[index].Visual);
        _particles.RemoveAt(index);
    }

    // ---- Snow: soft flakes in three depths, blown about by a changing wind, melting away near the bottom.
    private static readonly Brush[] SnowBrushes = [Glow(Color.FromArgb(120, 235, 243, 255), 0.5), Glow(Color.FromArgb(185, 242, 248, 255), 0.5), Glow(Color.FromArgb(235, 255, 255, 255), 0.55)];

    private void Snow()
    {
        Wind();
        var wanted = (int)Math.Clamp(W / 14, 22, 70);
        while (_particles.Count < wanted)
        {
            var layer = Dice.Next(3);
            var size = 3.5 + layer * 2.6 + Dice.NextDouble() * 2;
            var particle = Spawn(new Ellipse { Width = size, Height = size, Fill = SnowBrushes[layer] });
            particle.Layer = layer;
            particle.X = Dice.NextDouble() * W;
            particle.Y = Dice.NextDouble() * H;
            particle.VY = 0.35 + layer * 0.3 + Dice.NextDouble() * 0.25;
            particle.Phase = Dice.NextDouble() * 6.28;
            particle.Spin = 0.02 + Dice.NextDouble() * 0.04;     // how fast it sways
        }
        for (var i = _particles.Count - 1; i >= 0; i--)
        {
            var particle = _particles[i];
            particle.Phase += particle.Spin;
            particle.Y += particle.VY;
            particle.X += Math.Sin(particle.Phase) * (0.35 + particle.Layer * 0.15) + _wind * (0.25 + particle.Layer * 0.3);
            var melt = particle.Y > H * 0.82 ? Math.Max(0, 1 - (particle.Y - H * 0.82) / (H * 0.2)) : 1;
            particle.Visual.Opacity = melt;
            if (particle.Y > H + 4 || melt <= 0 || particle.X < -12 || particle.X > W + 12)
            {
                particle.Y = -8 - Dice.NextDouble() * 20;
                particle.X = Dice.NextDouble() * W;
            }
            Place(particle);
        }
    }

    // ---- Confetti: paper pieces that tumble (they turn edge-on and flat again), flutter and slow to a drift.
    private void Confetti()
    {
        Wind();
        var wanted = (int)Math.Clamp(W / 26, 14, 40);
        while (_particles.Count < wanted)
        {
            var colour = Party[Dice.Next(Party.Length)];
            var piece = new Rectangle
            {
                Width = 4 + Dice.NextDouble() * 4, Height = 7 + Dice.NextDouble() * 5, Fill = Frozen(colour), RadiusX = 0.8, RadiusY = 0.8,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            var particle = Spawn(piece);
            particle.X = Dice.NextDouble() * W;
            particle.Y = -Dice.NextDouble() * H;
            particle.VY = 0.9 + Dice.NextDouble() * 0.7;
            particle.Phase = Dice.NextDouble() * 6.28;           // flip angle
            particle.Spin = 0.12 + Dice.NextDouble() * 0.2;      // flip speed
            particle.Aux = Dice.NextDouble() * 360;              // rotation in the plane
            particle.VX = Dice.NextDouble() * 4 - 2;             // spin in the plane
        }
        foreach (var particle in _particles)
        {
            particle.Phase += particle.Spin;
            particle.Aux += particle.VX;
            particle.Y += particle.VY + Math.Sin(particle.Phase * 0.5) * 0.25;
            particle.X += Math.Sin(particle.Phase * 0.7) * 0.9 + _wind * 0.5;
            var flip = Math.Cos(particle.Phase);
            particle.Visual.RenderTransform = new TransformGroup
            {
                Children = [new ScaleTransform(Math.Max(0.12, Math.Abs(flip)), 1), new RotateTransform(particle.Aux)]
            };
            particle.Visual.Opacity = 0.55 + 0.45 * Math.Abs(flip);   // the face catches the light when it is flat
            if (particle.Y > H + 10)
            {
                particle.Y = -10;
                particle.X = Dice.NextDouble() * W;
            }
            Place(particle);
        }
    }

    // ---- Light rays: soft shafts that drift and breathe, with dust drifting up through them.
    private static readonly Brush ShaftBrush = ShaftFill();

    private static Brush ShaftFill()
    {
        var brush = new LinearGradientBrush(
            [new GradientStop(Color.FromArgb(0, 190, 225, 255), 0), new GradientStop(Color.FromArgb(120, 200, 230, 255), 0.5), new GradientStop(Color.FromArgb(0, 190, 225, 255), 1)],
            new Point(0, 0.5), new Point(1, 0.5));
        brush.Freeze();
        return brush;
    }

    private static readonly Brush DustBrush = Glow(Color.FromArgb(230, 255, 250, 225), 0.35);

    private void Rays()
    {
        if (_particles.Count == 0)
        {
            for (var index = 0; index < 4; index++)
            {
                var shaft = new Rectangle { Fill = ShaftBrush, RenderTransformOrigin = new Point(0.5, 0), Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 5 } };
                var particle = Spawn(shaft);
                particle.Kind = 0;
                particle.Phase = index * 1.7;
                particle.Spin = 0.006 + Dice.NextDouble() * 0.008;
                particle.Aux = 0.22 + index * 0.18;                         // where it rests (fraction of the width)
            }
            for (var index = 0; index < 16; index++)
            {
                var dust = Spawn(new Ellipse { Width = 3.5, Height = 3.5, Fill = DustBrush });
                dust.Kind = 1;
                dust.X = Dice.NextDouble() * W;
                dust.Y = Dice.NextDouble() * H;
                dust.VY = -(0.08 + Dice.NextDouble() * 0.18);
                dust.Phase = Dice.NextDouble() * 6.28;
            }
        }
        foreach (var particle in _particles)
        {
            particle.Phase += particle.Kind == 0 ? particle.Spin : 0.05;
            if (particle.Kind == 0)
            {
                var shaft = (Rectangle)particle.Visual;
                shaft.Height = H * 1.5;
                shaft.Width = Math.Max(10, W * (0.07 + 0.03 * Math.Sin(particle.Phase * 1.3)));
                particle.X = (particle.Aux + 0.08 * Math.Sin(particle.Phase)) * W - shaft.Width / 2;
                particle.Y = -H * 0.2;
                shaft.RenderTransform = new SkewTransform(-24, 0);
                shaft.Opacity = 0.35 + 0.3 * (0.5 + 0.5 * Math.Sin(particle.Phase * 2.1 + 1));   // breathing
            }
            else
            {
                particle.Y += particle.VY;
                particle.X += Math.Sin(particle.Phase) * 0.18;
                if (particle.Y < -4) { particle.Y = H + 2; particle.X = Dice.NextDouble() * W; }
                particle.Visual.Opacity = 0.2 + 0.7 * Math.Pow(0.5 + 0.5 * Math.Sin(particle.Phase * 1.6), 2);
            }
            Place(particle);
        }
    }

    // ---- Fireflies: each wanders smoothly, glows with a soft halo and blinks on its own rhythm.
    private static readonly Brush FireflyBrush = Glow(Color.FromArgb(255, 220, 255, 120), 0.5);

    private void Fireflies()
    {
        var wanted = (int)Math.Clamp(W / 70, 8, 22);
        while (_particles.Count < wanted)
        {
            var size = 9 + Dice.NextDouble() * 8;
            var particle = Spawn(new Ellipse { Width = size, Height = size, Fill = FireflyBrush });
            particle.X = Dice.NextDouble() * W;
            particle.Y = Dice.NextDouble() * H;
            particle.Phase = Dice.NextDouble() * 6.28;          // blink
            particle.Spin = 0.03 + Dice.NextDouble() * 0.05;
            particle.Aux = Dice.NextDouble() * 100;             // wander seed
        }
        foreach (var particle in _particles)
        {
            particle.Aux += 0.02;
            particle.Phase += particle.Spin;
            // two slow waves of different speed make a path that never repeats exactly
            particle.X += Math.Sin(particle.Aux * 1.3) * 0.45 + Math.Sin(particle.Aux * 0.41 + 2) * 0.35;
            particle.Y += Math.Cos(particle.Aux * 1.1) * 0.3 + Math.Sin(particle.Aux * 0.53) * 0.2;
            if (particle.X < -10) particle.X = W + 8; else if (particle.X > W + 10) particle.X = -8;
            particle.Y = Math.Clamp(particle.Y, 0, H - 8);
            var blink = Math.Pow(Math.Max(0, Math.Sin(particle.Phase)), 3);      // mostly dark, then a bright pulse
            particle.Visual.Opacity = 0.12 + 0.88 * blink;
            Place(particle);
        }
    }

    // ---- Stars: twinkling points of different brightness, a faint drift, and now and then a shooting star.
    private static readonly Brush StarBrush = Glow(Color.FromArgb(255, 255, 255, 255), 0.3);
    private static readonly Brush ShootingBrush = Tail(Color.FromArgb(230, 255, 255, 255));
    private double _nextShootingStar = 90;

    private void Stars()
    {
        var wanted = (int)Math.Clamp(W / 28, 16, 50);
        while (_particles.Count(p => p.Kind == 0) < wanted)
        {
            var size = 2 + Dice.NextDouble() * Dice.NextDouble() * 6;
            var particle = Spawn(new Ellipse { Width = size, Height = size, Fill = StarBrush });
            particle.Kind = 0;
            particle.X = Dice.NextDouble() * W;
            particle.Y = Dice.NextDouble() * H;
            particle.Phase = Dice.NextDouble() * 6.28;
            particle.Spin = 0.03 + Dice.NextDouble() * 0.09;
            particle.VX = 0.02 + size * 0.01;                    // nearer (bigger) stars drift a little faster
        }
        _nextShootingStar -= 1;
        if (_nextShootingStar <= 0 && W > 200)
        {
            _nextShootingStar = 160 + Dice.Next(220);
            var streak = Spawn(new Rectangle { Width = 1.6, Height = 26, Fill = ShootingBrush, RenderTransformOrigin = new Point(0.5, 0) });
            streak.Kind = 1;
            streak.X = W * (0.35 + Dice.NextDouble() * 0.6);
            streak.Y = -4;
            streak.VX = -(5 + Dice.NextDouble() * 2.5);
            streak.VY = 2.2 + Dice.NextDouble();
            streak.Life = 1;
            streak.Visual.RenderTransform = new RotateTransform(HeadAngle(streak.VX, streak.VY));
        }
        for (var i = _particles.Count - 1; i >= 0; i--)
        {
            var particle = _particles[i];
            if (particle.Kind == 1)
            {
                particle.X += particle.VX; particle.Y += particle.VY; particle.Life -= 0.022;
                if (particle.Life <= 0 || particle.Y > H + 10) { Remove(i); continue; }
                particle.Visual.Opacity = Math.Min(1, particle.Life * 2);
            }
            else
            {
                particle.Phase += particle.Spin;
                particle.X -= particle.VX;
                if (particle.X < -6) particle.X = W + 4;
                var shimmer = 0.5 + 0.5 * Math.Sin(particle.Phase) * Math.Sin(particle.Phase * 2.7 + 1);   // uneven, like real scintillation
                particle.Visual.Opacity = 0.2 + 0.8 * Math.Clamp(shimmer, 0, 1);
            }
            Place(particle);
        }
    }

    // ---- Fireworks: a rocket climbs with a trail, bursts into streaking sparks that slow in the air, fall and fade.
    private static readonly Dictionary<Color, (Brush Spark, Brush Flash)> FireworkBrushes = [];

    private static (Brush Spark, Brush Flash) FireworkBrush(Color colour)
    {
        if (!FireworkBrushes.TryGetValue(colour, out var brushes))
        {
            var white = Color.FromArgb(255, 255, 250, 235);
            var spark = new LinearGradientBrush(
                [new GradientStop(Color.FromArgb(0, colour.R, colour.G, colour.B), 0), new GradientStop(colour, 0.72), new GradientStop(white, 1)], new Point(0.5, 0), new Point(0.5, 1));
            spark.Freeze();
            brushes = (spark, Glow(Color.FromArgb(200, colour.R, colour.G, colour.B), 0.5));
            FireworkBrushes[colour] = brushes;
        }
        return brushes;
    }

    private void Fireworks()
    {
        _nextBurst -= 1;
        if (_nextBurst <= 0 && W > 120)
        {
            _nextBurst = 38 + Dice.Next(30);
            var colour = Party[Dice.Next(Party.Length)];
            var rocket = Spawn(new Rectangle { Width = 2, Height = 14, Fill = FireworkBrush(colour).Spark, RenderTransformOrigin = new Point(0.5, 0) });
            rocket.Kind = 0;
            rocket.X = W * (0.12 + Dice.NextDouble() * 0.76);
            rocket.Y = H + 4;
            rocket.VX = (Dice.NextDouble() - 0.5) * 0.6;
            rocket.VY = -(3.4 + Dice.NextDouble() * 1.4);
            rocket.Life = H * (0.18 + Dice.NextDouble() * 0.3);       // bursts when it climbs above this height
            rocket.Phase = Array.IndexOf(Party, colour);
            rocket.Visual.RenderTransform = new RotateTransform(HeadAngle(rocket.VX, rocket.VY));
        }
        for (var i = _particles.Count - 1; i >= 0; i--)
        {
            var particle = _particles[i];
            if (particle.Kind == 0)            // rocket
            {
                particle.X += particle.VX; particle.Y += particle.VY; particle.VY += 0.012;
                if (particle.Y <= particle.Life) { Burst(particle.X, particle.Y, Party[(int)particle.Phase]); Remove(i); continue; }
            }
            else if (particle.Kind == 1)       // spark
            {
                particle.VX *= 0.955; particle.VY = particle.VY * 0.955 + 0.045;    // the air slows it, gravity pulls it down
                particle.X += particle.VX; particle.Y += particle.VY;
                particle.Life -= 0.022 + particle.Spin;
                if (particle.Life <= 0 || particle.Y > H + 8) { Remove(i); continue; }
                var speed = Math.Sqrt(particle.VX * particle.VX + particle.VY * particle.VY);
                var streak = (Rectangle)particle.Visual;
                streak.Height = Math.Clamp(speed * 3.2, 3, 16);
                streak.RenderTransform = new RotateTransform(HeadAngle(particle.VX, particle.VY));
                particle.Visual.Opacity = Math.Min(1, particle.Life * 1.6) * (0.75 + 0.25 * Math.Sin(particle.Phase += 0.9));   // glitter
            }
            else                                // flash of the burst
            {
                particle.Life -= 0.09;
                if (particle.Life <= 0) { Remove(i); continue; }
                var flash = (Ellipse)particle.Visual;
                var size = 10 + (1 - particle.Life) * 46;
                flash.Width = flash.Height = size;
                particle.Visual.Opacity = particle.Life * 0.9;
                SetLeft(flash, particle.X - size / 2); SetTop(flash, particle.Y - size / 2);
                continue;
            }
            Place(particle);
        }
    }

    private void Burst(double x, double y, Color colour)
    {
        var (spark, flash) = FireworkBrush(colour);
        var glow = Spawn(new Ellipse { Width = 10, Height = 10, Fill = flash });
        glow.Kind = 2; glow.X = x; glow.Y = y; glow.Life = 1;
        var count = 34;
        for (var i = 0; i < count; i++)
        {
            var angle = (i + Dice.NextDouble() * 0.8) / count * Math.PI * 2;
            var speed = 1.2 + Dice.NextDouble() * 2.4;
            var piece = Spawn(new Rectangle { Width = 1.6, Height = 5, Fill = spark, RenderTransformOrigin = new Point(0.5, 0) });
            piece.Kind = 1; piece.X = x; piece.Y = y;
            piece.VX = Math.Cos(angle) * speed; piece.VY = Math.Sin(angle) * speed;
            piece.Life = 1; piece.Spin = Dice.NextDouble() * 0.012; piece.Phase = Dice.NextDouble() * 6.28;
        }
    }

    private void Drift(bool comets)
    {
        if (_particles.Count < Math.Clamp((W + H) / 45, 5, 22) && Dice.Next(5) == 0)
        {
            var size = Dice.Next(4, 14);
            var shape = new Ellipse { Width = comets ? size * 2.8 : size, Height = comets ? size * 0.34 : size,
                Fill = comets ? CometFill : Brushes.Transparent, Stroke = comets ? null : BubbleRim, StrokeThickness = 1 };
            var particle = Spawn(shape);
            particle.X = comets ? -shape.Width : Dice.NextDouble() * W;
            particle.Y = comets ? Dice.NextDouble() * H : H;
            particle.VX = comets ? 2 + Dice.NextDouble() * 5 : 0;
            particle.VY = comets ? 0.18 : -0.3 - Dice.NextDouble() * 0.8;
            particle.Phase = Dice.NextDouble() * Math.Tau;
            Place(particle);
        }
        for (var i = _particles.Count - 1; i >= 0; i--)
        {
            var particle = _particles[i];
            particle.X += particle.VX + Math.Sin(particle.Phase += 0.08) * 0.35;
            particle.Y += particle.VY;
            if (particle.X > W || particle.Y < -16 || particle.Y > H + 1)
            {
                Children.Remove(particle.Visual);
                _particles.RemoveAt(i);
            }
            else Place(particle);
        }
    }

    private static readonly Brush BubbleRim = Frozen(Color.FromArgb(125, 154, 224, 255));
    private static readonly Brush CometFill = new LinearGradientBrush(Color.FromArgb(0, 100, 180, 255), Color.FromArgb(202, 195, 232, 255), 0);

    private void Pet()
    {
        var vertical = H > W;
        var size = Math.Min(44, vertical ? W : H);
        var limit = Math.Max(0, (vertical ? H : W) - size);
        var now = _clock.Elapsed.TotalSeconds;
        if (_pet is null || _brain is null)
        {
            _pet = new DockCat(CatOptions.Coat);
            _brain = new CatBrain(Dice) { Activity = _still ? CatActivity.Off : CatOptions.Activity };
            Children.Add(_pet.View);
            _brain.Place(Dice.NextDouble() * limit);
            CatOptions.Hook();
            CatOptions.Reacted += OnCatEvent;
            CatOptions.Changed += OnCatOptions;
            Microsoft.Win32.SystemEvents.SessionSwitch += OnSession;
            _brain.Notify(CatEvent.FirstAppearance, now);
        }
        var activity = _still ? CatActivity.Off : CatOptions.Activity;
        _brain.Activity = activity;
        var pointer = ReadPointer(vertical, size, out var near);
        _brain.Tick(now, limit, new CatContext(pointer));
        _pet.View.Width = _pet.View.Height = size;
        _pet.Show(_brain, now, vertical);
        // The cat steps out of the way of a pointer that is right on it, so it never hides a hovered label or menu.
        _pet.View.Opacity = near && activity != CatActivity.Off ? 0.3 : 1;
        SetLeft(_pet.View, vertical ? (W - size) / 2 : _brain.Position);
        SetTop(_pet.View, vertical ? _brain.Position : 0);
        var interval = _brain.TickMilliseconds;
        if (interval == 0) _timer.Stop();
        else if (_timer.Interval.TotalMilliseconds != interval) _timer.Interval = TimeSpan.FromMilliseconds(interval);
    }

    /// <summary>The pointer along the dock (where the cat's start would be to stand under it), or null when it is not over the dock.</summary>
    private double? ReadPointer(bool vertical, double size, out bool near)
    {
        near = false;
        if (_still || CatOptions.Activity != CatActivity.Playful || !IsVisible || !GetCursorPos(out var cursor)) return null;
        var point = PointFromScreen(new Point(cursor.X, cursor.Y));
        if (point.X < -12 || point.Y < -12 || point.X > W + 12 || point.Y > H + 12) return null;
        var along = (vertical ? point.Y : point.X) - size / 2;
        near = _brain is not null && Math.Abs(along - _brain.Position) < size * 0.45;
        return along;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    private static void Place(Particle particle)
    {
        SetLeft(particle.Visual, particle.X);
        SetTop(particle.Visual, particle.Y);
    }
}
