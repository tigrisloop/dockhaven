using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;
using Dockhaven.Widgets;
using Windows.Media.Control;

namespace Dockhaven;

/// <summary>
/// Standby: a calm full-screen face on one display, for a PC that is charging and not in use. This window opens, feeds and closes it; the
/// picture itself is <see cref="StandbyFace"/>. A key, a click or tap, or the wheel closes it (the three player buttons are the exception);
/// losing the focus, locking the PC, sleeping or changing the displays closes it too, so it never covers a full-screen app, the lock screen
/// or a UAC prompt. Timers: one set to the next minute, and one for the next lyric line only while a timed lyric plays.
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
        else OpenByPerson();
    }

    /// <summary>Opened by hand: when a full-screen app keeps it closed, that is said, so it does not look broken.</summary>
    internal static void OpenByPerson()
    {
        if (!IsOpen && FullScreen.AppInFront()) Ui.ShowHud("IconMonitor", UiText.Get("StandbyFullScreen"));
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
        window.Activate(); // the keyboard belongs to it at once: a key press must close it, not reach the app behind
    }

    private readonly App _app;
    private readonly Display _display;
    private readonly StandbyFace _face;
    private readonly DispatcherTimer _minute = new(DispatcherPriority.Background);
    private IDisposable? _prayerWatch;
    private DateTime _prayerDay = DateTime.Today;
    private bool _closed;
    private readonly DispatcherTimer _lyricTimer = new(DispatcherPriority.Background);
    /// <summary>Runs out a few seconds after the last mouse movement: the pointer and the hint go.</summary>
    private readonly DispatcherTimer _rest = new() { Interval = TimeSpan.FromSeconds(4) };
    /// <summary>One shot, after Windows has settled who has the keyboard.</summary>
    private readonly DispatcherTimer _settle = new() { Interval = Grace };
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(1.5);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DateTime _openedAt = DateTime.UtcNow;
    private readonly bool _holdingDisplay;
    private int _step, _minutes;
    private PrayerSchedule.CachedSchedule? _schedule;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private Lyrics.Line[] _lines = [];
    private string? _lyricKey;
    private string _title = "", _artist = "";
    private ImageSource? _cover;
    private bool _playing, _weatherStarted, _pressed;
    private int _songVersion;
    private Point _mouse;

    private StandbyWindow(App app)
    {
        Services.MinimizeGuard.Watch(this);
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

        _face = new StandbyFace(() => Media(s => s.TrySkipPreviousAsync()), () => Media(s => s.TryTogglePlayPauseAsync()), () => Media(s => s.TrySkipNextAsync()));
        _face.ShowLyric(null);
        _face.Animate = app.FeaturePreferences.Current.Animate;
        Content = _face;

        PreviewKeyDown += (_, e) =>
        {
            // Modifier and Narrator keys, Tab and Enter or Space on a player button do not close it: a keyboard or screen-reader user can reach the buttons.
            if (!StandbyLogic.KeyCloses(e.Key, _face.OnControls(Keyboard.FocusedElement as DependencyObject), e.IsRepeat)) return;
            e.Handled = true;
            CloseByPerson();
        };
        // Pressed and released here (a tap arrives as the same two): closed on the press, the release would land on the window behind.
        PreviewMouseDown += (_, e) =>
        {
            if (_face.OnControls(e.OriginalSource as DependencyObject)) return;
            e.Handled = _pressed = true;
        };
        PreviewMouseUp += (_, e) =>
        {
            if (!_pressed) return;
            e.Handled = true;
            CloseByPerson();
        };
        PreviewMouseWheel += (_, e) => { e.Handled = true; CloseByPerson(); };
        PreviewMouseMove += (_, e) =>
        {
            // Windows also reports a "move" when the picture moves under a pointer that lies still.
            var at = e.GetPosition(this);
            if (at == _mouse) return;
            _mouse = at;
            Rest(false);
        };
        _rest.Tick += (_, _) => Rest(true);
        Deactivated += (_, _) =>
        {
            // A moment of grace while Windows hands the focus over; after that, any other window coming forward closes it.
            if (DateTime.UtcNow - _openedAt > Grace) Dismiss();
        };
        _settle.Tick += (_, _) =>
        {
            // The keyboard went elsewhere during that moment (the panel or menu it was opened from closing): taken back once.
            _settle.Stop();
            if (!IsActive) Activate();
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

    /// <summary>At rest nothing moves the mouse: the pointer and the hint are put away, so they are not lit for hours in one place.</summary>
    private void Rest(bool resting)
    {
        _rest.Stop();
        Cursor = resting ? Cursors.None : Cursors.Arrow;
        _face.Awake = !resting;
        if (!resting) _rest.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (PresentationSource.FromVisual(this) is HwndSource source && Displays.TryGetAreas(_display.Handle, out var bounds, out _))
        {
            // First onto that display, then over all of it: coming from a display with another scale, Windows resizes the window on the way.
            Displays.MoveToDisplay(source.Handle, _display);
            Displays.Move(source.Handle, bounds);
        }
        // Started before the first picture: started after it, the picture would show, go black and fade in.
        if (_app.FeaturePreferences.Current.Animate) _face.BeginAnimation(OpacityProperty, Motion.FromTo(0, 1, 400));
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (_closed) return;
        Rest(false);
        _settle.Start();
        Tick();
        var weather = WeatherRefresh.Shared;
        weather.SetCity(_app.FeaturePreferences.Current.WidgetOptions.WeatherCity);
        weather.Updated += RenderWeather;
        _app.FeaturePreferences.Changed += OnPreferencesChanged;
        weather.Start();
        _weatherStarted = true;
        RenderWeather();
        _ = LoadPrayerAsync();
        _ = StartMediaAsync();
    }

    private void Tick()
    {
        var now = DateTime.Now;
        _face.ShowClock(now, _app.Prefs.HijriAdjust);
        // Against burn-in: a few pixels every third minute.
        if (_minutes++ % 3 == 0) _face.Drift(StandbyLogic.PixelShift(_step++));
        RenderPrayer(now);
        // The next tick is the next minute (a few milliseconds after it starts).
        _minute.Interval = TimeSpan.FromSeconds(60 - now.Second) - TimeSpan.FromMilliseconds(now.Millisecond) + TimeSpan.FromMilliseconds(40);
        _minute.Start();
        // A new day needs a new schedule (the cached one is for yesterday); a missing one is tried again every ten minutes.
        if ((_schedule is null && _minutes % 10 == 0) || _prayerDay != DateTime.Today) _ = LoadPrayerAsync();
    }

    // ---- Weather and prayer ------------------------------------------------------------------

    private void RenderWeather() => _face.ShowWeather(WeatherRefresh.Shared.Report,
        RegionUnits.IsFahrenheit(_app.FeaturePreferences.Current.WidgetOptions.TemperatureUnit));

    private void OnPreferencesChanged(object? sender, EventArgs e) => RenderWeather();

    private async Task LoadPrayerAsync()
    {
        var options = _app.FeaturePreferences.Current.WidgetOptions;
        var day = DateTime.Today;
        var place = PrayerSchedule.LocationFor(_app.Prefs.PrayerLocation, options.PrayerCity, options.PrayerCountry);
        var key = PrayerSchedule.KeyFor(day, options.PrayerCity, options.PrayerCountry, PrayerSchedule.LocationKey(place));
        _prayerDay = day;
        // The schedule is shared by whoever watches its key; without its own watch the load below is refused (and there is
        // no card) whenever the prayer reminder, a prayer tile or the quick strip is not showing.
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
        if (_schedule is not { } schedule) { _face.ShowPrayer(null); return; }
        var skipped = PrayerReminder.Skipped(_app.FeaturePreferences.Current.PrayerSkip);
        var times = schedule.Times.Where(p => PrayerReminder.Prayers.Contains(p.Key) && !skipped.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value);
        _face.ShowPrayer(NextPrayer.Find(now, times) is { } next ? (next.Name, times[next.Name], next.Remaining) : null);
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
            manager.SessionsChanged += OnManagerSessionsChanged; // the player on the card need not be Windows' current one
            PlayerChoice.Shared.Changed += Attach;
            Attach();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { NoSong(); }
    }

    private void OnManagerSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, object args) => Dispatcher.BeginInvoke(Attach);
    private void OnManagerSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args) => Dispatcher.BeginInvoke(Attach);

    private void Attach()
    {
        Detach();
        if (_closed) return;
        // The player that is playing, as the music tile chooses it (Windows' "current" one can be a video paused long ago).
        try { _session = _manager is null ? null : MediaSessions.Choose(_manager.GetCurrentSession(), _manager.GetSessions(), null); }
        catch (COMException) { _session = null; }
        if (_session is not null)
        {
            _session.MediaPropertiesChanged += OnSongChanged;
            _session.PlaybackInfoChanged += OnPlaybackChanged;
        }
        _ = RefreshSongAsync();
    }

    private void Detach()
    {
        if (_session is null) return;
        _session.MediaPropertiesChanged -= OnSongChanged;
        _session.PlaybackInfoChanged -= OnPlaybackChanged;
        _session = null;
    }

    private void OnSongChanged(GlobalSystemMediaTransportControlsSession sender, object args) => Dispatcher.BeginInvoke(() => _ = RefreshSongAsync());
    private void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession sender, object args) => Dispatcher.BeginInvoke(ShowSong);

    private async Task RefreshSongAsync()
    {
        var version = ++_songVersion; // players report one song several times in a row; only the newest answer is used
        if (_session is not { } session) { NoSong(); return; }
        try
        {
            var props = await session.TryGetMediaPropertiesAsync();
            if (_closed || version != _songVersion) return;
            var (title, artist) = (props.Title?.Trim() ?? "", props.Artist?.Trim() ?? "");
            if (title.Length == 0) { NoSong(); return; }
            // The cover and the lines on screen belong to the song before this one.
            if ((title, artist) != (_title, _artist)) (_cover, _lyricKey, _lines) = (null, null, []);
            (_title, _artist) = (title, artist);
            ShowSong();
            if (await ReadCoverAsync(props.Thumbnail) is { } cover && !_closed && version == _songVersion)
            {
                _cover = cover;
                ShowSong();
            }
            if (!_closed && version == _songVersion) await LoadLyricsAsync(session, title, artist, props.AlbumTitle ?? "");
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { if (version == _songVersion) NoSong(); }
    }

    /// <summary>The player's cover at the size of the card, or null when it has none or sends a broken one.</summary>
    private static async Task<ImageSource?> ReadCoverAsync(Windows.Storage.Streams.IRandomAccessStreamReference? reference)
    {
        if (reference is null) return null;
        try
        {
            using var stream = await reference.OpenReadAsync();
            using var memory = new MemoryStream();
            await stream.AsStreamForRead().CopyToAsync(memory);
            memory.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 256;
            image.StreamSource = memory;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is COMException or IOException or NotSupportedException or InvalidOperationException or FileFormatException or ArgumentException) { return null; }
    }

    private void NoSong()
    {
        if (_closed) return;
        (_title, _artist, _cover, _lyricKey, _lines) = ("", "", null, null, []);
        ShowSong();
    }

    /// <summary>Puts the song and the player's state on the card and starts or stops following the lyrics.</summary>
    private void ShowSong()
    {
        if (_closed) return;
        try { _playing = _title.Length > 0 && _session?.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; }
        catch (COMException) { _playing = false; }
        _face.ShowSong(_title, _artist, _cover, _playing);
        ShowLyric();
    }

    private async Task LoadLyricsAsync(GlobalSystemMediaTransportControlsSession session, string title, string artist, string album)
    {
        if (!Lyrics.Enabled) return;
        var key = $"{title}|{artist}|{album}";
        if (key == _lyricKey) return;
        _lyricKey = key;
        _lines = [];
        ShowLyric();
        var lines = await Lyrics.FindAsync(title, artist, album, LyricClock.Length(session), session.SourceAppUserModelId);
        if (_closed || key != _lyricKey) return; // closed meanwhile: do not start the lyric timer on a window that is gone
        _lines = lines;
        if (lines.Length == 0) _lyricKey = null;
        ShowLyric();
    }

    /// <summary>The line being sung now. The timer waits for the next line, and runs only while a timed lyric plays.</summary>
    private void ShowLyric()
    {
        _lyricTimer.Stop();
        if (_closed) return;
        if (_session is null || _lines.Length == 0 || _lines[0].Seconds < 0) { _face.ShowLyric(null); return; }
        var position = LyricClock.LineTime(LyricClock.Now(_session), LyricOffsets.Get(_title, _artist));
        var index = Lyrics.IndexAt(_lines, position);
        _face.ShowLyric(index >= 0 ? _lines[index].Text : "");
        if (!_playing) return;
        _lyricTimer.Interval = StandbyLogic.NextLyricCheck(position, index + 1 < _lines.Length ? _lines[index + 1].Seconds : null);
        _lyricTimer.Start();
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
        _rest.Stop();
        _settle.Stop();
        _lifetime.Cancel();
        _lifetime.Dispose();
        Detach();
        if (_manager is not null)
        {
            _manager.CurrentSessionChanged -= OnManagerSessionChanged;
            _manager.SessionsChanged -= OnManagerSessionsChanged;
            PlayerChoice.Shared.Changed -= Attach;
        }
        _manager = null;
        _prayerWatch?.Dispose();
        _prayerWatch = null;
        SessionPause.Changed -= OnSessionChanged;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPower;
        WeatherRefresh.Shared.Updated -= RenderWeather;
        _app.FeaturePreferences.Changed -= OnPreferencesChanged;
        if (_weatherStarted) WeatherRefresh.Shared.Stop(); // counted: one more stop than starts would stop the dock's own weather
        if (_holdingDisplay) SetThreadExecutionState(0x80000000 /* ES_CONTINUOUS: back to Windows' own setting */);
        if (ReferenceEquals(_open, this)) _open = null;
    }

    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint state);
}
