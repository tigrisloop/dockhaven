using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>
/// The picture of the Standby screen: the clock, the date, the Hijri date and up to three equal cards (weather, next prayer, music).
/// It only shows what it is given and holds no timer, so it can be drawn off screen. A card with nothing to say is not there and the
/// others move to the middle. Every size comes from <see cref="StandbyLogic.Measure"/>.
/// </summary>
internal sealed class StandbyFace : Grid
{
    /// <summary>One card: a picture with two lines beside it, a thin rule, and a line under it.</summary>
    private sealed class Card : Border
    {
        internal readonly Grid Picture = new();
        internal readonly TextBlock Head = Line(FontWeights.SemiBold), Sub = Line(opacity: 0.68), Foot = Line(opacity: 0.85);
        internal readonly Border Rule = new() { Height = 1, Opacity = 0.12 };
        internal readonly DockPanel Bottom = new();
        internal readonly DockPanel Top = new();
        internal readonly StackPanel Text = new() { VerticalAlignment = VerticalAlignment.Center };

        internal Card()
        {
            Visibility = Visibility.Collapsed;
            Picture.FlowDirection = FlowDirection.LeftToRight; // a cover is never mirrored
            Text.Children.Add(Head);
            Text.Children.Add(Sub);
            DockPanel.SetDock(Picture, Dock.Left);
            Top.Children.Add(Picture);
            Top.Children.Add(Text);
            Foot.VerticalAlignment = VerticalAlignment.Center;
            var rows = new Grid();
            rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rows.RowDefinitions.Add(new RowDefinition());
            Grid.SetRow(Rule, 1);
            Grid.SetRow(Bottom, 2);
            rows.Children.Add(Top);
            rows.Children.Add(Rule);
            rows.Children.Add(Bottom);
            Child = rows;
        }
    }

    private readonly SolidColorBrush _ink = new(Colors.White), _plate = new(Color.FromArgb(0x17, 255, 255, 255));
    private readonly TranslateTransform _shift = new();
    private readonly StackPanel _stack = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _cards = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _time = new() { HorizontalAlignment = HorizontalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
    private readonly TextBlock _date = Line(), _hijri = Line(opacity: 0.68), _hint = Line(opacity: 0.45), _city = Line(opacity: 0.85);
    private readonly Card _weather = new(), _prayer = new(), _music = new();
    private readonly Path _prayerIcon, _noCover, _play;
    private readonly Ellipse _prayerPlate = new();
    private readonly Border _cover = new();
    private readonly StackPanel _controls = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private WeatherReport? _report;
    private StandbyLogic.Sizes _sizes;
    private bool _awake = true;

    internal StandbyFace(Action previous, Action playPause, Action next)
    {
        SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "InterfaceFont");
        FlowDirection = UiText.Current.FlowDirection;
        Language = UiText.ContentLanguage;
        Background = Brushes.Black;

        _prayerPlate.Fill = _plate;
        _prayerIcon = Ui.Icon("IconMoon", 24, _ink, null, 1.6);
        _prayer.Picture.Children.Add(_prayerPlate);
        _prayer.Picture.Children.Add(_prayerIcon);
        _noCover = Ui.Icon("IconMusic", 24, _ink, null, 1.6);
        _cover.Background = _plate;
        _cover.Child = _noCover;
        _music.Picture.Children.Add(_cover);

        DockPanel.SetDock(_weather.Foot, Dock.Right);
        _weather.Bottom.Children.Add(_weather.Foot);
        _city.VerticalAlignment = VerticalAlignment.Center;
        _weather.Bottom.Children.Add(_city);
        _prayer.Bottom.Children.Add(_prayer.Foot);
        // The song's line may take two rows: it is the one text here that must not be cut short.
        _music.Foot.TextWrapping = TextWrapping.Wrap;
        DockPanel.SetDock(_controls, Dock.Right);
        _music.Bottom.Children.Add(_controls);
        _music.Bottom.Children.Add(_music.Foot);

        _play = Ui.Glyph("GlyphPlay", 24, _ink, null);
        _controls.Children.Add(ControlButton(Ui.Glyph("GlyphPrevious", 24, _ink, null), "MediaPrevious", previous));
        _controls.Children.Add(ControlButton(_play, "MediaPlayPause", playPause));
        _controls.Children.Add(ControlButton(Ui.Glyph("GlyphNext", 24, _ink, null), "MediaNext", next));

        foreach (var card in Cards)
        {
            card.Background = _plate;
            card.Rule.Background = _ink;
            foreach (var line in new[] { card.Head, card.Sub, card.Foot }) line.Foreground = _ink;
            _cards.Children.Add(card);
        }
        foreach (var line in new[] { _time, _date, _hijri, _hint, _city }) line.Foreground = _ink;
        _date.HorizontalAlignment = _hijri.HorizontalAlignment = _hint.HorizontalAlignment = HorizontalAlignment.Center;
        _hint.VerticalAlignment = VerticalAlignment.Bottom;
        _hint.Text = UiText.Get("StandbyCloseHint");
        foreach (UIElement part in new UIElement[] { _time, _date, _hijri, _cards }) _stack.Children.Add(part);
        _stack.RenderTransform = _shift;
        Children.Add(_stack);
        Children.Add(_hint);
        SizeChanged += (_, e) => Fit(e.NewSize);
    }

    private Card[] Cards => [_weather, _prayer, _music];

    private static TextBlock Line(FontWeight? weight = null, double opacity = 1) => new()
    {
        FontWeight = weight ?? FontWeights.Normal, Opacity = opacity, TextTrimming = TextTrimming.CharacterEllipsis
    };

    /// <summary>A song's own words read in their own direction, whatever the language of the app.</summary>
    private static void PutSongText(TextBlock block, string text)
    {
        block.Text = text;
        block.FlowDirection = Lyrics.IsRightToLeft(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        block.HorizontalAlignment = HorizontalAlignment.Left; // from the side the card starts on
    }

    // ---- What it shows ---------------------------------------------------------------------

    internal void ShowClock(DateTime now, int hijriAdjust)
    {
        _time.Text = TimeFormat.HourMinute(now);
        System.Windows.Automation.AutomationProperties.SetName(_time, TimeFormat.Short(now));
        var culture = CultureInfo.GetCultureInfo(UiText.Get("CultureName"));
        _date.Text = TimeFormat.Date(now, culture, StandbyLogic.DateFormat(culture));
        _hijri.Text = Hijri.TryOf(now, hijriAdjust, out var hijri) ? TimeFormat.Digits($"{hijri.Day} {UiText.Get("StandbyHijriMonth" + hijri.Month)} {hijri.Year}") : "";
        _hijri.Visibility = _hijri.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        // At night the picture dims and turns amber.
        var night = StandbyLogic.IsNight(now);
        _ink.Color = night ? Color.FromRgb(0xFF, 0xB8, 0x6B) : Colors.White;
        _plate.Color = Color.FromArgb(0x17, _ink.Color.R, _ink.Color.G, _ink.Color.B);
        _stack.Opacity = night ? 0.55 : 1;
    }

    internal void ShowWeather(WeatherReport? report)
    {
        _report = report;
        _weather.Visibility = report is null ? Visibility.Collapsed : Visibility.Visible;
        if (report is null) return;
        _weather.Head.Text = Degrees(report.Temperature);
        _weather.Sub.Text = WeatherService.Describe(report.Code);
        _city.Text = report.City;
        _weather.Foot.Text = $"{Degrees(report.TodayMax)} / {Degrees(report.TodayMin)}";
        DrawWeather();

        static string Degrees(double value) => double.IsFinite(value) ? TimeFormat.Digits(Math.Round(value).ToString("0", CultureInfo.InvariantCulture)) + "°" : "–";
    }

    private void DrawWeather()
    {
        _weather.Picture.Children.Clear();
        if (_report is { } report && _sizes.Picture > 0) _weather.Picture.Children.Add(WeatherArt.Create(report.Code, report.IsDay, _sizes.Picture));
    }

    /// <summary>The next prayer (Fajr, Dhuhr, Asr, Maghrib, Isha), its time today and how long until it; null hides the card.</summary>
    internal void ShowPrayer((string Name, TimeSpan At, TimeSpan Remaining)? next)
    {
        _prayer.Visibility = next is null ? Visibility.Collapsed : Visibility.Visible;
        if (next is not { } prayer) return;
        _prayer.Head.Text = UiText.Get("Pray" + prayer.Name);
        _prayer.Sub.Text = TimeFormat.Short(prayer.At);
        var minutes = (int)Math.Ceiling(Math.Max(0, prayer.Remaining.TotalMinutes));
        _prayer.Foot.Text = TimeFormat.Digits(minutes >= 60 ? UiText.Format("PrayLeftHours", minutes / 60, minutes % 60) : UiText.Format("PrayLeftMinutes", minutes));
        _prayerIcon.SetResourceReference(Path.DataProperty, prayer.Name switch { "Fajr" => "IconSunrise", "Maghrib" => "IconSunset", "Isha" => "IconMoon", _ => "IconSun" });
    }

    /// <summary>The song, its cover and the player's state; an empty title hides the card.</summary>
    internal void ShowSong(string title, string artist, ImageSource? cover, bool playing)
    {
        _music.Visibility = string.IsNullOrWhiteSpace(title) ? Visibility.Collapsed : Visibility.Visible;
        PutSongText(_music.Head, title);
        PutSongText(_music.Sub, artist);
        _music.Sub.Visibility = string.IsNullOrWhiteSpace(artist) ? Visibility.Collapsed : Visibility.Visible;
        _cover.Background = cover is null ? _plate : new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
        _noCover.Visibility = cover is null ? Visibility.Visible : Visibility.Collapsed;
        _play.SetResourceReference(Path.DataProperty, playing ? "GlyphPause" : "GlyphPlay");
    }

    /// <summary>The line being sung; null when the song has no timed lyrics (the player buttons then stand in the middle).</summary>
    internal void ShowLyric(string? line)
    {
        _music.Foot.Visibility = line is null ? Visibility.Collapsed : Visibility.Visible;
        _music.Bottom.LastChildFill = line is not null;
        _controls.HorizontalAlignment = line is null ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        DockPanel.SetDock(_controls, line is null ? Dock.Top : Dock.Right);
        PutSongText(_music.Foot, line ?? "");
    }

    /// <summary>Moves the picture a few pixels, against burn-in.</summary>
    internal void Drift((int X, int Y) by) => (_shift.X, _shift.Y) = by;

    /// <summary>Dockhaven's own animation setting.</summary>
    internal bool Animate { get; set; } = true;

    /// <summary>Somebody is at the mouse: the "press a key" line shows. It fades when they are gone, so it is not lit all night.</summary>
    internal bool Awake
    {
        get => _awake;
        set
        {
            if (_awake == value) return;
            _awake = value;
            _hint.BeginAnimation(OpacityProperty, new DoubleAnimation(value ? 0.45 : 0, TimeSpan.FromMilliseconds(Animate && SystemParameters.ClientAreaAnimation ? 400 : 0)));
        }
    }

    /// <summary>Is this one of the player buttons: a click or Enter there runs the player and does not close Standby.</summary>
    internal bool OnControls(DependencyObject? node)
    {
        for (; node is not null; node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if (ReferenceEquals(node, _controls)) return true;
        return false;
    }

    // ---- Sizes -----------------------------------------------------------------------------

    private void Fit(Size room)
    {
        var s = _sizes = StandbyLogic.Measure(room.Width, room.Height);
        _time.FontSize = s.Time;
        _time.LineHeight = s.Time * 1.12;
        _date.FontSize = s.Date;
        _hijri.FontSize = s.Hijri;
        _hijri.Margin = new Thickness(0, s.Unit * 0.006, 0, 0);
        _hint.FontSize = s.Small;
        _hint.Margin = new Thickness(0, 0, 0, s.Unit * 0.03);
        _cards.Orientation = s.Stacked ? Orientation.Vertical : Orientation.Horizontal;
        _cards.Margin = new Thickness(0, s.Unit * 0.075 - s.Gap / 2, 0, 0);
        _city.FontSize = s.Sub;
        _city.Margin = new Thickness(0, 0, s.Pad, 0);
        foreach (var card in Cards)
        {
            card.Width = s.CardWidth;
            card.Height = s.CardHeight;
            card.Margin = new Thickness(s.Gap / 2);
            card.Padding = new Thickness(s.Pad);
            card.CornerRadius = new CornerRadius(s.Pad * 1.1);
            card.Picture.Width = card.Picture.Height = card.Top.Height = s.Picture;
            card.Picture.Margin = new Thickness(0, 0, s.Pad * 0.8, 0);
            card.Rule.Margin = new Thickness(0, s.Pad * 0.6, 0, 0);
            card.Bottom.Margin = new Thickness(0, s.Pad * 0.5, 0, 0);
            card.Head.FontSize = s.Head;
            card.Sub.Margin = new Thickness(0, s.Unit * 0.006, 0, 0); // Arabic letters reach below their line
            card.Sub.FontSize = card.Foot.FontSize = s.Sub;
        }
        _prayerIcon.Width = _prayerIcon.Height = _noCover.Width = _noCover.Height = s.Picture * 0.46;
        _cover.CornerRadius = new CornerRadius(s.Picture * 0.16);
        _music.Foot.FontSize = s.Lyric;
        foreach (var button in _controls.Children.OfType<Border>())
        {
            button.Padding = new Thickness(s.Button * 0.28);
            button.CornerRadius = new CornerRadius(s.Button / 2);
            if (button.Child is Path glyph) glyph.Width = glyph.Height = s.Button * 0.44;
        }
        DrawWeather();
    }

    private static Border ControlButton(Path glyph, string nameKey, Action click)
    {
        var button = new Border { Child = glyph, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        button.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        // A name for the screen reader, a Tab stop, Enter and Space; a light plate shows the pointer and the keyboard focus.
        ScreenReader.Press(button, () => UiText.Get(nameKey), click);
        void Plate() => button.Background = button.IsMouseOver || button.IsKeyboardFocused ? Lit : Brushes.Transparent;
        button.MouseEnter += (_, _) => Plate();
        button.MouseLeave += (_, _) => Plate();
        button.GotKeyboardFocus += (_, _) => Plate();
        button.LostKeyboardFocus += (_, _) => Plate();
        return button;
    }

    private static readonly Brush Lit = Ui.Solid(0x33, 0xFF, 0xFF, 0xFF);
}
