using Path = System.Windows.Shapes.Path;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;
using Dockhaven.Widgets;
using Windows.Media.Control;

namespace Dockhaven;

/// <summary>
/// Standby: a calm full-screen face on one display, for a PC that is charging and not in use. A big clock, the date with the Hijri
/// date, the weather, the next prayer with its countdown, and what is playing with its controls and the line being sung.
/// A key, a click or the wheel closes it (the three player buttons are the exception); losing the focus, locking the PC, sleeping
/// or changing the displays closes it too, so it never covers a full-screen app, the lock screen or a UAC prompt. From 22:00 it
/// dims and turns amber, and the picture drifts a few pixels every three minutes. One timer, set to the next minute; a second
/// one (0.3 s) only while a synced lyric plays.
/// </summary>
internal sealed class StandbyWindow : Window
{
    private static StandbyWindow? _open;
    private static bool _closedByPerson;

    internal static bool IsOpen => _open is not null;

    /// <summary>True when the last Standby was closed by the person (the automatic start then waits for new input).</summary>
    internal static bool ClosedByPerson { get => _closedByPerson; set => _closedByPerson = value; }

    internal static void Toggle()
    {
        if (_open is { } open) open.Dismiss();
        else Open();
    }

    internal static void Open()
    {
        if (_open is not null || Application.Current is not App app || Displays.Read().Length == 0) return;
        // The same rule for the hotkey and the automatic start: Standby never covers a game, a video or a presentation.
        if (FullScreen.AppInFront()) return;
        var window = new StandbyWindow(app);
        _open = window;
        window.Show();
    }

    private readonly App _app;
    private readonly Display _display;
    private readonly SolidColorBrush _ink = new(Colors.White);
    private readonly Grid _root = new() { Background = Brushes.Black };
    private readonly TranslateTransform _shift = new();
    private readonly TextBlock _time = new() { FontWeight = FontWeights.Light, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _date = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _hijri = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly ContentControl _weatherIcon = new() { Focusable = false, Margin = new Thickness(0, 0, 12, 0) };
    private readonly TextBlock _weather = new();
    private readonly TextBlock _city = new();
    private readonly TextBlock _prayer = new();
    private readonly TextBlock _countdown = new();
    private readonly TextBlock _song = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _lyric = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _hint = new();
    private readonly StackPanel _controls = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), Opacity = 0.7 };
    private readonly DispatcherTimer _minute = new(DispatcherPriority.Background);
    private IDisposable? _prayerWatch;
    private DateTime _prayerDay = DateTime.Today;
    private bool _closed;
    private readonly DispatcherTimer _lyricTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DateTime _openedAt = DateTime.UtcNow;
    private readonly bool _holdingDisplay;
    private int _step, _minutes;
    private PrayerSchedule.CachedSchedule? _schedule;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private Lyrics.Line[] _lines = [];
    private string? _lyricKey, _title = "", _artist = "";
    private bool _playing;
    private readonly Path _playGlyph;

    private StandbyWindow(App app)
    {
        _app = app;
        var displays = Displays.Read();
        _display = StandbyLogic.Pick(displays, d => d.Key, app.FeaturePreferences.Current.StandbyDisplay);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = true;
        Topmost = true;
        Background = Brushes.Black;
        Title = "Dockhaven Standby";
        WindowStartupLocation = WindowStartupLocation.Manual;
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        UseLayoutRounding = true;
        Cursor = Cursors.Arrow;
        System.Windows.Automation.AutomationProperties.SetName(this, UiText.Get("StandbyTitle"));

        Look(_date, 0.045, FontWeights.Normal);
        Look(_hijri, 0.032, FontWeights.Normal, 0.7);
        Look(_weather, 0.05, FontWeights.SemiBold);
        Look(_city, 0.024, FontWeights.Normal, 0.7);
        Look(_prayer, 0.03, FontWeights.SemiBold);
        Look(_countdown, 0.05, FontWeights.Light);
        Look(_song, 0.03, FontWeights.SemiBold);
        Look(_lyric, 0.026, FontWeights.Normal, 0.85);
        Look(_hint, 0.018, FontWeights.Normal, 0.4);
        _time.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding { Source = _ink });
        _hint.Text = UiText.Get("StandbyCloseHint");
        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        _hint.VerticalAlignment = VerticalAlignment.Bottom;
        _hint.Margin = new Thickness(0, 0, 0, 18);

        _playGlyph = Ui.Glyph("GlyphPlay", 26, _ink, null);
        _controls.Children.Add(ControlButton(Ui.Glyph("GlyphPrevious", 26, _ink, null), "MediaPrevious", () => Media(s => s.TrySkipPreviousAsync())));
        _controls.Children.Add(ControlButton(_playGlyph, "MediaPlayPause", () => Media(s => s.TryTogglePlayPauseAsync())));
        _controls.Children.Add(ControlButton(Ui.Glyph("GlyphNext", 26, _ink, null), "MediaNext", () => Media(s => s.TrySkipNextAsync())));
        _controls.MouseEnter += (_, _) => _controls.Opacity = 1;
        _controls.MouseLeave += (_, _) => _controls.Opacity = 0.7;

        var weather = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var weatherText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        weatherText.Children.Add(_weather);
        weatherText.Children.Add(_city);
        weather.Children.Add(_weatherIcon);
        weather.Children.Add(weatherText);
        var prayer = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        prayer.Children.Add(_prayer);
        prayer.Children.Add(_countdown);
        var media = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        media.Children.Add(_song);
        media.Children.Add(_lyric);
        media.Children.Add(_controls);

        var cards = new Grid { Margin = new Thickness(60, 40, 60, 0) };
        for (var i = 0; i < 3; i++) cards.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (var (card, column) in new[] { (weather, 0), ((StackPanel)prayer, 1), (media, 2) })
        {
            var holder = new Border { Child = card, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 520, Padding = new Thickness(12) };
            Grid.SetColumn(holder, column);
            cards.Children.Add(holder);
        }
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(_time);
        stack.Children.Add(_date);
        stack.Children.Add(_hijri);
        stack.Children.Add(cards);
        stack.RenderTransform = _shift;
        _root.Children.Add(stack);
        _root.Children.Add(_hint);
        Content = _root;
        SizeChanged += (_, _) => Fit();

        PreviewKeyDown += (_, e) =>
        {
            // Modifier and Narrator keys, Tab and Enter or Space on a player button do not close it: a keyboard or screen-reader user can reach the buttons.
            var onButton = Keyboard.FocusedElement is DependencyObject focused && Inside(focused, _controls);
            if (!StandbyLogic.KeyCloses(e.Key, onButton)) return;
            e.Handled = true;
            CloseByPerson();
        };
        PreviewMouseDown += (_, e) =>
        {
            if (Inside(e.OriginalSource as DependencyObject, _controls)) return;
            e.Handled = true;
            CloseByPerson();
        };
        PreviewMouseWheel += (_, _) => CloseByPerson();
        PreviewTouchDown += (_, _) => CloseByPerson();
        Deactivated += (_, _) =>
        {
            // A moment of grace while Windows hands the focus over; after that, any other window coming forward closes it.
            if ((DateTime.UtcNow - _openedAt).TotalSeconds > 1.5) Dismiss();
        };
        SessionPause.Changed += OnSessionChanged;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPower;
        _minute.Tick += (_, _) => Tick();
        _lyricTimer.Tick += (_, _) => ShowLyric();

        // Windows' own setting returns by itself when this bit is cleared on close; off unless asked.
        if (app.FeaturePreferences.Current.StandbyKeepAwake && BatteryStatus.OnMainsPower())
        {
            SetThreadExecutionState(0x80000000 | 0x00000002 /* ES_CONTINUOUS | ES_DISPLAY_REQUIRED */);
            _holdingDisplay = true;
        }
    }

    private static void Look(TextBlock block, double heightShare, FontWeight weight, double opacity = 1)
    {
        block.FontWeight = weight;
        block.Opacity = opacity;
        block.Tag = heightShare;
    }

    private void Fit()
    {
        var height = ActualHeight > 0 ? ActualHeight : 900;
        _time.FontSize = height * 0.34;
        foreach (var block in new[] { _date, _hijri, _weather, _city, _prayer, _countdown, _song, _lyric, _hint })
        {
            block.FontSize = Math.Max(11, height * (double)block.Tag);
            block.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding { Source = _ink });
        }
    }

    private static FrameworkElement ControlButton(Path glyph, string nameKey, Action click)
    {
        var button = new Border { Child = glyph, Padding = new Thickness(14, 8, 14, 8), Background = Brushes.Transparent, Cursor = Cursors.Hand, CornerRadius = new CornerRadius(12) };
        button.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        // A name for the screen reader, a Tab stop, Enter and Space; a light plate shows where the keyboard focus is.
        ScreenReader.Press(button, () => UiText.Get(nameKey), click);
        button.GotKeyboardFocus += (_, _) => button.Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255));
        button.LostKeyboardFocus += (_, _) => button.Background = Brushes.Transparent;
        return button;
    }

    private static bool Inside(DependencyObject? node, DependencyObject container)
    {
        for (; node is not null; node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if (ReferenceEquals(node, container)) return true;
        return false;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (PresentationSource.FromVisual(this) is HwndSource source && Displays.TryGetAreas(_display.Handle, out var bounds, out _))
            Displays.Move(source.Handle, bounds);
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        Fit();
        Tick();
        var weather = WeatherRefresh.Shared;
        weather.SetCity(_app.FeaturePreferences.Current.WidgetOptions.WeatherCity);
        weather.Updated += RenderWeather;
        weather.Start();
        RenderWeather();
        _ = LoadPrayerAsync();
        _ = StartMediaAsync();
    }

    private void Tick()
    {
        var now = DateTime.Now;
        _time.Text = TimeFormat.HourMinute(now);
        System.Windows.Automation.AutomationProperties.SetName(_time, TimeFormat.Short(now));
        _date.Text = TimeFormat.Date(now, CultureInfo.GetCultureInfo(UiText.Get("CultureName")), "dddd, d MMMM");
        _hijri.Text = TimeFormat.Digits(Hijri.Format(now, _app.Prefs.HijriAdjust, UiText.Current.Language == AppLanguage.Arabic));
        _hijri.Visibility = _hijri.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        // Night: dim and amber. Pixel drift every third minute.
        var night = StandbyLogic.IsNight(now);
        _ink.Color = night ? Color.FromRgb(0xFF, 0xB8, 0x6B) : Colors.White;
        _root.Opacity = night ? 0.55 : 1;
        if (_minutes++ % 3 == 0)
        {
            var (x, y) = StandbyLogic.PixelShift(_step++);
            _shift.X = x;
            _shift.Y = y;
        }
        RenderPrayer(now);
        // The next tick is the next minute (a few milliseconds after it starts).
        _minute.Interval = TimeSpan.FromSeconds(60 - now.Second) - TimeSpan.FromMilliseconds(now.Millisecond) + TimeSpan.FromMilliseconds(40);
        _minute.Start();
        // A new day needs a new schedule (the cached one is for yesterday); a missing one is tried again every ten minutes.
        if ((_schedule is null && _minutes % 10 == 0) || _prayerDay != DateTime.Today) _ = LoadPrayerAsync();
    }

    // ---- Weather and prayer ------------------------------------------------------------------

    private void RenderWeather()
    {
        if (WeatherRefresh.Shared.Report is not { } report)
        {
            _weather.Text = "–";
            _city.Text = "";
            _weatherIcon.Content = null;
            return;
        }
        _weather.Text = Math.Round(report.Temperature).ToString("0", CultureInfo.InvariantCulture) + "°";
        _city.Text = report.City + " · " + WeatherService.Describe(report.Code);
        _weatherIcon.Content = WeatherArt.Create(report.Code, report.IsDay, Math.Max(36, ActualHeight * 0.07));
    }

    private async Task LoadPrayerAsync()
    {
        var options = _app.FeaturePreferences.Current.WidgetOptions;
        var day = DateTime.Today;
        var place = PrayerSchedule.LocationFor(_app.Prefs.PrayerLocation, options.PrayerCity, options.PrayerCountry);
        var key = PrayerSchedule.KeyFor(day, options.PrayerCity, options.PrayerCountry, PrayerSchedule.LocationKey(place));
        _prayerDay = day;
        // The schedule is shared by whoever watches its key; without its own watch the load below is refused (and the card stays on
        // "loading") whenever the prayer reminder, a prayer tile or the quick strip is not showing.
        _prayerWatch?.Dispose();
        _prayerWatch = PrayerSchedule.Watch(key, () => !_closing && !_closed, () => Dispatcher.BeginInvoke(() => { if (!_closed) RenderPrayer(DateTime.Now); }));
        _schedule = PrayerSchedule.TryGetCached(key);
        if (_schedule is null)
        {
            try
            {
                await PrayerSchedule.GetAsync(key, PrayerSchedule.CreateFetch(key, day, options.PrayerCity, options.PrayerCountry, place), _lifetime.Token);
                _schedule = PrayerSchedule.TryGetCached(key);
            }
            catch (Exception ex) when (PrayerSchedule.IsFetchFailure(ex)) { }
        }
        if (_closed) return;
        RenderPrayer(DateTime.Now);
    }

    private void RenderPrayer(DateTime now)
    {
        if (_schedule is not { } schedule)
        {
            _prayer.Text = UiText.Get("StandbyPrayerLoading");
            _countdown.Text = "";
            return;
        }
        var skipped = PrayerReminder.Skipped(_app.FeaturePreferences.Current.PrayerSkip);
        var times = schedule.Times.Where(p => PrayerReminder.Prayers.Contains(p.Key) && !skipped.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value);
        if (NextPrayer.Find(now, times) is not { } next) { _prayer.Text = ""; _countdown.Text = ""; return; }
        _prayer.Text = UiText.ArabicText("Pray" + next.Name) + " · " + TimeFormat.Short(times[next.Name]);
        _countdown.Text = TimeFormat.Digits(NextPrayer.Countdown(next.Remaining));
    }

    // ---- What is playing ---------------------------------------------------------------------

    private async Task StartMediaAsync()
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_closed) return;
            _manager = manager;
            manager.CurrentSessionChanged += OnManagerSessionChanged;
            Attach();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { ShowSong("", false); }
    }

    private void OnManagerSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, object args) => Dispatcher.BeginInvoke(Attach);

    private void Attach()
    {
        Detach();
        if (_closed) return;
        _session = _manager?.GetCurrentSession();
        if (_session is not null)
        {
            _session.MediaPropertiesChanged += Changed;
            _session.PlaybackInfoChanged += Changed;
        }
        _ = RefreshSongAsync();
    }

    private void Detach()
    {
        if (_session is null) return;
        _session.MediaPropertiesChanged -= Changed;
        _session.PlaybackInfoChanged -= Changed;
        _session = null;
    }

    private void Changed(GlobalSystemMediaTransportControlsSession sender, object args) => Dispatcher.BeginInvoke(() => _ = RefreshSongAsync());

    private async Task RefreshSongAsync()
    {
        if (_session is null) { ShowSong("", false); return; }
        try
        {
            var props = await _session.TryGetMediaPropertiesAsync();
            if (_closed) return;
            var playing = _session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            _title = props.Title ?? "";
            _artist = props.Artist ?? "";
            ShowSong(string.IsNullOrWhiteSpace(_title) ? "" : _title + (string.IsNullOrWhiteSpace(_artist) ? "" : " · " + _artist), playing);
            if (!string.IsNullOrWhiteSpace(_title)) await LoadLyricsAsync(_session, _title, _artist, props.AlbumTitle ?? "");
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { ShowSong("", false); }
    }

    private void ShowSong(string text, bool playing)
    {
        if (_closed) return;
        _playing = playing;
        _song.Text = text.Length == 0 ? UiText.Get("StandbyNothingPlaying") : text;
        _controls.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _playGlyph.SetResourceReference(Path.DataProperty, playing ? "GlyphPause" : "GlyphPlay");
        if (text.Length == 0) { _lines = []; _lyricKey = null; _lyric.Text = ""; }
        // The 0.3 s timer exists only while a synced lyric is playing.
        if (_playing && _lines.Length > 0 && _lines[0].Seconds >= 0) _lyricTimer.Start();
        else _lyricTimer.Stop();
    }

    private async Task LoadLyricsAsync(GlobalSystemMediaTransportControlsSession session, string title, string artist, string album)
    {
        if (!Lyrics.Enabled) { _lines = []; _lyric.Text = ""; return; }
        var key = $"{title}|{artist}|{album}";
        if (key == _lyricKey) return;
        _lyricKey = key;
        _lines = [];
        _lyric.Text = "";
        double length = 0;
        try { if (session.GetTimelineProperties() is { } t) length = (t.EndTime - t.StartTime).TotalSeconds; }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { }
        var lines = await Lyrics.FindAsync(title, artist, album, length);
        if (_closed || key != _lyricKey) return; // closed meanwhile: do not start the lyric timer on a window that is gone
        _lines = lines;
        if (lines.Length == 0) _lyricKey = null;
        else if (_playing && lines[0].Seconds >= 0) _lyricTimer.Start();
    }

    private void ShowLyric()
    {
        if (_session is null || _lines.Length == 0) return;
        try
        {
            if (_session.GetTimelineProperties() is not { } timeline) return;
            var position = (timeline.Position - timeline.StartTime).TotalSeconds + (DateTimeOffset.Now - timeline.LastUpdatedTime).TotalSeconds;
            var index = Lyrics.IndexAt(_lines, position + LyricOffsets.Get(_title ?? "", _artist ?? "") + 0.25);
            _lyric.Text = index >= 0 ? _lines[index].Text : "";
            _lyric.FlowDirection = index >= 0 && Lyrics.IsRightToLeft(_lines[index].Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { }
    }

    private async void Media(Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> command)
    {
        try { if (_session is not null) await command(_session); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { }
    }

    // ---- Closing -----------------------------------------------------------------------------

    private void CloseByPerson()
    {
        _closedByPerson = true;
        Dismiss();
    }

    private bool _closing;

    /// <summary>Close() throws while the window is already closing (a Deactivated arrives during the close), so every close goes here.</summary>
    private void Dismiss()
    {
        if (_closing || _closed) return;
        _closing = true;
        Close();
    }

    /// <summary>Any close (Dismiss, the application shutting down, a log-off) marks the window as closing, so a Deactivated or a queued Dismiss that follows does nothing.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        _closing = true;
        base.OnClosing(e);
    }

    private void OnSessionChanged()
    {
        if (SessionPause.Paused) Dispatcher.BeginInvoke(Dismiss);
    }

    private void OnDisplaysChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Dismiss);

    private void OnPower(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Suspend) Dispatcher.BeginInvoke(Dismiss);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _closed = true;
        _minute.Stop();
        _lyricTimer.Stop();
        _lifetime.Cancel();
        _lifetime.Dispose();
        Detach();
        if (_manager is not null) _manager.CurrentSessionChanged -= OnManagerSessionChanged;
        _manager = null;
        _prayerWatch?.Dispose();
        _prayerWatch = null;
        SessionPause.Changed -= OnSessionChanged;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPower;
        WeatherRefresh.Shared.Updated -= RenderWeather;
        WeatherRefresh.Shared.Stop();
        if (_holdingDisplay) SetThreadExecutionState(0x80000000 /* ES_CONTINUOUS: back to Windows' own setting */);
        if (ReferenceEquals(_open, this)) _open = null;
    }

    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint state);
}
