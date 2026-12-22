using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// The picture of the music card and the music desktop widget in one of ten looks (see <see cref="PlayerLooks"/>): the cover, a record
/// that spins under a tonearm, a cassette and seven more, drawn in PlayerLookView.Looks.cs. All vector shapes. Nothing moves unless <see cref="PlayerLooks.ShouldMove"/> allows it (playing, shown,
/// animations on, no battery saver, not locked). Every build makes new elements and new transforms: a parented one is never used again.
/// </summary>
internal sealed partial class PlayerLookView : Grid
{
    // What the current look does; each builder fills these in and Build empties them.
    private readonly List<Action<bool>> _movers = [];   // starts (true) or stops (false) one endless movement
    private Action<bool>? _pose;                        // playing or paused: the arm comes down, a lamp lights...
    private Action<double>? _follow;                    // how far into the song
    private bool? _posed;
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
        FlowDirection = FlowDirection.LeftToRight; // a picture: Arabic must not mirror the cover or the way the tape runs
        IsVisibleChanged += (_, _) => Refresh();
        Unloaded += (_, _) => Refresh();
        Unloaded += (_, _) => { SessionPause.Changed -= OnSessionChanged; PowerSaver.Changed -= OnPowerChanged; };
        Loaded += (_, _) => { SessionPause.Changed -= OnSessionChanged; PowerSaver.Changed -= OnPowerChanged; SessionPause.Changed += OnSessionChanged; PowerSaver.Changed += OnPowerChanged; Refresh(); };
    }

    private void OnSessionChanged() => Dispatcher.BeginInvoke(Refresh);
    private void OnPowerChanged() => Dispatcher.BeginInvoke(Refresh);

    internal string Look => _look;

    internal void Set(string look, ImageSource? cover, bool playing, double progress = 0)
    {
        look = PlayerLooks.Clean(look);
        if (look != _look || !ReferenceEquals(cover, _cover) || Children.Count == 0)
        {
            _look = look;
            _cover = cover;
            Build();
        }
        _playing = playing;
        SetProgress(progress);
    }

    /// <summary>How far into the song (0 to 1): tape packs, needles and progress lines follow it. Both owners call this
    /// every second, so a battery saver or animations switch flipped by hand (which raises no event) is noticed here.</summary>
    internal void SetProgress(double progress)
    {
        _progress = Math.Clamp(double.IsNaN(progress) ? 0 : progress, 0, 1);
        _follow?.Invoke(_progress);
        Refresh();
    }

    private void Build()
    {
        foreach (var mover in _movers) mover(false); // a clock left on a detached element would go on ticking
        _movers.Clear();
        _pose = null;
        _follow = null;
        _posed = null;
        Children.Clear();
        // The cassette is half as wide again: it takes that room, or shrinks to the narrower one it gets (the upright desktop widget).
        Width = Height = _look == PlayerLooks.Cassette ? double.NaN : _size;
        _moving = false;
        switch (_look)
        {
            case PlayerLooks.Vinyl: BuildVinyl(); break;
            case PlayerLooks.Cassette: BuildCassette(); break;
            case PlayerLooks.Cd: BuildCd(); break;
            case PlayerLooks.Radio: BuildRadio(); break;
            case PlayerLooks.Equalizer: BuildEqualizer(); break;
            case PlayerLooks.Wave: BuildWave(); break;
            case PlayerLooks.Gramophone: BuildGramophone(); break;
            case PlayerLooks.Reels: BuildReels(); break;
            case PlayerLooks.Mp3: BuildMp3(); break;
            default: BuildCard(); break;
        }
    }

    private Brush CoverBrush()
    {
        if (_cover is null) return Ui.Solid("#26FFFFFF");
        var brush = new ImageBrush(_cover) { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        if (brush.CanFreeze) brush.Freeze();
        return brush;
    }

    private void BuildCard()
    {
        var face = new Border { CornerRadius = new CornerRadius(_size * 0.125), Background = CoverBrush() };
        if (_cover is null) face.Child = new ContentControl { Content = Ui.Icon("IconMusic", _size * 0.31, Ui.WhiteSoft), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Children.Add(face);
    }

    /// <summary>Starts or stops the movement as the conditions change.</summary>
    internal void Refresh()
    {
        var move = PlayerLooks.ShouldMove(_playing, IsVisible && IsLoaded, AnimationsAllowed, PowerSaver.Active, SessionPause.Paused);
        if (move != _moving) Move(move);
        if (_posed == _playing) return;
        _posed = _playing;
        _pose?.Invoke(_playing);
    }

    internal void Move(bool move)
    {
        _moving = move;
        foreach (var mover in _movers) mover(move);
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

    /// <summary>An endless movement through the levels and back to the first; when it stops it goes to rest, or holds the value it had when rest is null.</summary>
    private void Swing(IAnimatable target, DependencyProperty property, double seconds, double? rest, params double[] levels)
    {
        var swing = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(seconds), RepeatBehavior = RepeatBehavior.Forever };
        for (var i = 0; i <= levels.Length; i++)
            swing.KeyFrames.Add(new EasingDoubleKeyFrame(levels[i % levels.Length], KeyTime.FromPercent((double)i / levels.Length), Soft));
        Timeline.SetDesiredFrameRate(swing, SpinFrameRate);
        swing.Freeze();
        var owner = (DependencyObject)target;
        _movers.Add(on =>
        {
            if (on) { target.BeginAnimation(property, swing); return; }
            if (rest is { } value) { Glide(target, property, value); return; }
            var held = owner.GetValue(property);
            target.BeginAnimation(property, null);
            owner.SetValue(property, held);
        });
    }

    /// <summary>One short move to a value, which then stays without a clock; at once when nothing may move.</summary>
    private void Glide(IAnimatable target, DependencyProperty property, double to, int milliseconds = 420)
    {
        var owner = (DependencyObject)target;
        var from = (double)owner.GetValue(property);
        owner.SetValue(property, to);
        if (!IsLoaded || !IsVisible || !AnimationsAllowed || PowerSaver.Active || SessionPause.Paused) { target.BeginAnimation(property, null); return; }
        var glide = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Soft, FillBehavior = FillBehavior.Stop };
        Timeline.SetDesiredFrameRate(glide, SpinFrameRate);
        target.BeginAnimation(property, glide);
    }

    private static readonly SineEase Soft = MakeSoft();

    private static SineEase MakeSoft()
    {
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        ease.Freeze(); // shared by every view, also across threads in the tests
        return ease;
    }
}
