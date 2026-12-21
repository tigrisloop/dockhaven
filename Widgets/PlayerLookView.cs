using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// The picture of the music card and the music desktop widget in one of three looks (see <see cref="PlayerLooks"/>): the cover, a record
/// that spins with a tonearm that lifts on pause, or a cassette with turning reels whose tape follows the song. All vector shapes.
/// Nothing moves unless <see cref="PlayerLooks.ShouldMove"/> allows it (playing, shown, animations on, no battery saver, not locked).
/// </summary>
internal sealed class PlayerLookView : Grid
{
    private readonly RotateTransform _disc = new(), _reelLeft = new(), _reelRight = new(), _arm = new(0);
    // Made again for every cassette build: the old reels, which still hold the packs, are only detached from the tree.
    private Ellipse _packLeft = new(), _packRight = new();
    private string _look = PlayerLooks.Card;
    private ImageSource? _cover;
    private bool _playing;
    private double _progress, _size;
    private bool _moving;

    internal PlayerLookView(double size)
    {
        _size = size;
        Width = size;
        Height = size;
        ClipToBounds = true;
        IsVisibleChanged += (_, _) => Refresh();
        Unloaded += (_, _) => Refresh();
        SessionPause.Changed += OnSessionChanged;
        PowerSaver.Changed += OnPowerChanged;
        Unloaded += (_, _) => { SessionPause.Changed -= OnSessionChanged; PowerSaver.Changed -= OnPowerChanged; };
        Loaded += (_, _) => { SessionPause.Changed -= OnSessionChanged; PowerSaver.Changed -= OnPowerChanged; SessionPause.Changed += OnSessionChanged; PowerSaver.Changed += OnPowerChanged; Refresh(); };
    }

    private void OnSessionChanged() => Dispatcher.BeginInvoke(Refresh);
    private void OnPowerChanged() => Dispatcher.BeginInvoke(Refresh);

    internal string Look => _look;

    internal void Set(string look, ImageSource? cover, bool playing, double progress = 0)
    {
        look = PlayerLooks.Clean(look);
        if (look != _look || !ReferenceEquals(cover, _cover))
        {
            _look = look;
            _cover = cover;
            Build();
        }
        _playing = playing;
        SetProgress(progress);
        Refresh();
    }

    /// <summary>How far into the song (0 to 1): the cassette's tape moves from one reel to the other.</summary>
    internal void SetProgress(double progress)
    {
        _progress = Math.Clamp(double.IsNaN(progress) ? 0 : progress, 0, 1);
        if (_look != PlayerLooks.Cassette) return;
        var (left, right) = PlayerLooks.TapePacks(_progress, _size * 0.075, _size * 0.17);
        _packLeft.Width = _packLeft.Height = left * 2;
        _packRight.Width = _packRight.Height = right * 2;
    }

    private void Build()
    {
        Children.Clear();
        Width = _look == PlayerLooks.Cassette ? _size * 1.5 : _size;
        _moving = false;
        _disc.BeginAnimation(RotateTransform.AngleProperty, null);
        _reelLeft.BeginAnimation(RotateTransform.AngleProperty, null);
        _reelRight.BeginAnimation(RotateTransform.AngleProperty, null);
        switch (_look)
        {
            case PlayerLooks.Vinyl: BuildVinyl(); break;
            case PlayerLooks.Cassette: BuildCassette(); break;
            default: BuildCard(); break;
        }
    }

    private Brush CoverBrush(Stretch stretch = Stretch.UniformToFill)
    {
        if (_cover is null) return Ui.Solid("#26FFFFFF");
        var brush = new ImageBrush(_cover) { Stretch = stretch };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        return brush;
    }

    private void BuildCard()
    {
        var face = new Border { CornerRadius = new CornerRadius(_size * 0.125), Background = CoverBrush() };
        if (_cover is null) face.Child = new ContentControl { Content = Ui.Icon("IconMusic", _size * 0.31, Ui.WhiteSoft), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Children.Add(face);
    }

    // ---- Vinyl: a black record with grooves and a sheen, the cover as its label, and a tonearm that comes down onto it.
    private void BuildVinyl()
    {
        var s = _size;
        var record = new Grid { Width = s * 0.9, Height = s * 0.9, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _disc };
        record.Children.Add(new Ellipse { Fill = new RadialGradientBrush(Color.FromRgb(36, 36, 40), Color.FromRgb(10, 10, 12)) });
        foreach (var ring in new[] { 0.94, 0.86, 0.78, 0.7, 0.62 })
            record.Children.Add(new Ellipse { Width = s * 0.9 * ring, Height = s * 0.9 * ring, Stroke = Ui.Solid("#1AFFFFFF"), StrokeThickness = 0.6 });
        // Two light wedges: they show the record turning.
        foreach (var angle in new[] { 25.0, 205.0 })
            record.Children.Add(new Path
            {
                Data = Geometry.Parse(WedgePath(s)),
                Fill = new LinearGradientBrush(Color.FromArgb(0x00, 255, 255, 255), Color.FromArgb(0x30, 255, 255, 255), 0),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = new RotateTransform(angle), RenderTransformOrigin = new Point(0, 0), Margin = new Thickness(0)
            });
        record.Children.Add(new Ellipse { Width = s * 0.34, Height = s * 0.34, Fill = CoverBrush() });
        record.Children.Add(new Ellipse { Width = s * 0.05, Height = s * 0.05, Fill = Ui.Solid("#FF101012") });
        Children.Add(record);
        // The tonearm: its pivot at the top right; turned in (playing) it rests on the grooves, turned out (paused) it is lifted away.
        var arm = new Canvas { Width = s, Height = s, IsHitTestVisible = false };
        var pivot = new Point(s * 0.9, s * 0.12);
        arm.Children.Add(new Ellipse { Width = s * 0.13, Height = s * 0.13, Fill = Ui.Solid("#FFB8B8C0"), Margin = new Thickness(pivot.X - s * 0.065, pivot.Y - s * 0.065, 0, 0) });
        var bar = new Path
        {
            Data = Geometry.Parse(ArmPath(s)),
            Stroke = Ui.Solid("#FFD8D8E0"), StrokeThickness = Math.Max(2, s * 0.035), StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
        };
        arm.Children.Add(bar);
        arm.Children.Add(new Rectangle { Width = s * 0.07, Height = s * 0.11, RadiusX = 2, RadiusY = 2, Fill = Ui.Solid("#FF303036"), Margin = new Thickness(pivot.X - s * 0.1 - s * 0.045, s * 0.66 - s * 0.02, 0, 0), RenderTransform = new RotateTransform(-18, s * 0.045, s * 0.02) });
        arm.RenderTransformOrigin = new Point(pivot.X / s, pivot.Y / s);
        arm.RenderTransform = _arm;
        _arm.Angle = LiftedAngle;
        Children.Add(arm);
    }

    /// <summary>The light wedge on the record as path data. Always with a dot as the decimal mark: the geometry parser reads nothing else, and a comma region (Turkish, German...) would turn 6.72 into "6,72".</summary>
    internal static string WedgePath(double s) => string.Create(CultureInfo.InvariantCulture,
        $"M0,0 L{s * 0.45:0.##},{-s * 0.07:0.##} A{s * 0.45:0.##},{s * 0.45:0.##} 0 0 1 {s * 0.45:0.##},{s * 0.07:0.##} Z");

    /// <summary>The tonearm's bar as path data, with a dot as the decimal mark whatever the region.</summary>
    internal static string ArmPath(double s) => string.Create(CultureInfo.InvariantCulture,
        $"M{s * 0.9:0.##},{s * 0.12:0.##} L{s * 0.9:0.##},{s * 0.5:0.##} L{s * 0.9 - s * 0.1:0.##},{s * 0.66:0.##}");

    private const double LiftedAngle = -34, PlayingAngle = 0;

    // ---- Cassette: a body with a window onto two reels; the tape packs move from the left reel to the right as the song goes on.
    private void BuildCassette()
    {
        var w = _size * 1.5;
        var h = _size * 0.96;
        var body = new Border
        {
            CornerRadius = new CornerRadius(h * 0.09), Background = new LinearGradientBrush(Color.FromRgb(58, 58, 66), Color.FromRgb(30, 30, 36), 90),
            BorderBrush = Ui.Solid("#33FFFFFF"), BorderThickness = new Thickness(1)
        };
        Children.Add(body);
        // The label: the cover as a small sticker above the window.
        var label = new Border
        {
            Width = w * 0.82, Height = h * 0.3, CornerRadius = new CornerRadius(h * 0.04), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, h * 0.09, 0, 0), Background = Ui.Solid("#FFEDE6D6"), ClipToBounds = true
        };
        var art = new Border { Width = h * 0.3, Background = CoverBrush(), HorizontalAlignment = HorizontalAlignment.Left };
        var stripes = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(h * 0.34, 0, h * 0.05, 0) };
        foreach (var color in new[] { "#FFC0392B", "#FFE08A1E", "#FF2C7A7B" })
            stripes.Children.Add(new Rectangle { Height = Math.Max(1.5, h * 0.035), Margin = new Thickness(0, h * 0.012, 0, h * 0.012), Fill = Ui.Solid(color), RadiusX = 1, RadiusY = 1 });
        label.Child = new Grid { Children = { art, stripes } };
        Children.Add(label);
        // The window with the reels.
        var window = new Border
        {
            Width = w * 0.7, Height = h * 0.34, CornerRadius = new CornerRadius(h * 0.17), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, h * 0.5, 0, 0), Background = Ui.Solid("#FF14141A"), BorderBrush = Ui.Solid("#55FFFFFF"), BorderThickness = new Thickness(1), ClipToBounds = true
        };
        var reels = new Grid();
        double hub = h * 0.085;
        _packLeft = new Ellipse();
        _packRight = new Ellipse();
        _packLeft.Fill = _packRight.Fill = Ui.Solid("#FF4A3426");
        reels.Children.Add(Reel(w * 0.2, _packLeft, _reelLeft, hub, HorizontalAlignment.Center, -w * 0.215));
        reels.Children.Add(Reel(w * 0.2, _packRight, _reelRight, hub, HorizontalAlignment.Center, w * 0.215));
        window.Child = reels;
        Children.Add(window);
        SetProgress(_progress);
    }

    private static UIElement Reel(double centre, Ellipse pack, RotateTransform spin, double hub, HorizontalAlignment align, double dx)
    {
        var reel = new Grid { HorizontalAlignment = align, VerticalAlignment = VerticalAlignment.Center, RenderTransform = new TranslateTransform(dx, 0), Width = hub * 2.4, Height = hub * 2.4 };
        reel.Children.Add(pack);
        var spokes = new Grid { Width = hub * 2, Height = hub * 2, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = spin };
        spokes.Children.Add(new Ellipse { Fill = Ui.Solid("#FFD9D9DE") });
        for (var i = 0; i < 3; i++) // three bars crossing at the middle make six spokes
            spokes.Children.Add(new Rectangle { Width = hub * 0.3, Height = hub * 1.7, Fill = Ui.Solid("#FF202026"), RadiusX = 1, RadiusY = 1, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(i * 60) });
        spokes.Children.Add(new Ellipse { Width = hub * 0.55, Height = hub * 0.55, Fill = Ui.Solid("#FF8A8A92") });
        reel.Children.Add(spokes);
        return reel;
    }

    /// <summary>Starts or stops the movement as the conditions change.</summary>
    internal void Refresh()
    {
        var move = PlayerLooks.ShouldMove(_playing, IsVisible && IsLoaded, AnimationsAllowed, PowerSaver.Active, SessionPause.Paused);
        if (_look == PlayerLooks.Vinyl) MoveArm(_playing && AnimationsAllowed ? PlayingAngle : LiftedAngle);
        if (move == _moving || _look == PlayerLooks.Card) return;
        _moving = move;
        if (_look == PlayerLooks.Vinyl) Spin(_disc, move, 2.4);
        else if (_look == PlayerLooks.Cassette)
        {
            Spin(_reelLeft, move, 3.2, reverse: true);
            Spin(_reelRight, move, 2.6, reverse: true);
        }
    }

    private static bool AnimationsAllowed => SystemParameters.ClientAreaAnimation && (Application.Current is not App app || app.FeaturePreferences.Current.Animate);

    internal const int SpinFrameRate = 24;

    private static void Spin(RotateTransform transform, bool on, double seconds, bool reverse = false)
    {
        if (!on)
        {
            var angle = transform.Angle;
            transform.BeginAnimation(RotateTransform.AngleProperty, null);
            transform.Angle = angle % 360; // it stays where it stopped
            return;
        }
        var from = transform.Angle % 360;
        var spin = new DoubleAnimation(from, from + (reverse ? -360 : 360), TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(spin, SpinFrameRate); // a slow turn needs no 60 fps repaint of a layered window
        transform.BeginAnimation(RotateTransform.AngleProperty, spin);
    }

    private void MoveArm(double target)
    {
        if (Math.Abs(_arm.Angle - target) < 0.01 && !_armAnimating) return;
        _armAnimating = true;
        var animation = new DoubleAnimation(target, TimeSpan.FromMilliseconds(IsLoaded && AnimationsAllowed ? 520 : 1)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
        animation.Completed += (_, _) => { _armAnimating = false; };
        _arm.BeginAnimation(RotateTransform.AngleProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private bool _armAnimating;
}
