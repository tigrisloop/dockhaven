using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Dockhaven.Services;
using Dockhaven.Services.Notifications;
using Dockhaven.Services.Widgets;
using Dockhaven.Widgets;
using Windows.Media.Control;

namespace Dockhaven;

/// <summary>
/// A black pill at the top centre of the primary screen, like the Mac menu bar's island: the clock, what is playing,
/// the notification bell and the battery, with the live cards (<see cref="LiveActivities"/>) under them. Pointing at it (or
/// clicking it) opens a panel with the player controls, the volume and the notifications. A click never takes the focus;
/// the keyboard comes in from the dock keyboard (Alt+Shift+D, then I). Built in, no other program needed.
/// </summary>
public sealed partial class IslandWindow : Window
{
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private readonly App _app = (App)Application.Current;
    private readonly TextBlock _time = Label(15, FontWeights.SemiBold);
    private readonly TextBlock _song = Label(12.5, FontWeights.Normal);
    private readonly TextBlock _battery = Label(12.5, FontWeights.Normal);
    // A moon while quiet mode (by hand or by the schedule) is on.
    private readonly FrameworkElement _moon = Widgets.Ui.Icon("IconMoon", 13, Brushes.White);
    private readonly TextBlock _now = Label(13, FontWeights.SemiBold);
    private readonly TextBlock _date = Label(12, FontWeights.Normal);
    private readonly TextBlock _ramadan = Label(12.5, FontWeights.SemiBold);
    private readonly TextBlock _dua = Label(12, FontWeights.Normal);
    private readonly TextBlock _play = Glyph("", 16);
    private readonly Slider _volume = new() { Minimum = 0, Maximum = 100, Width = 190, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _badge;
    private readonly TextBlock _badgeText;
    private readonly Grid _bell;
    private readonly StackPanel _detail = new() { Margin = new Thickness(0, 10, 0, 2), Visibility = Visibility.Collapsed };
    private readonly Border _pill;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _hover = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private readonly List<GlobalSystemMediaTransportControlsSession> _watched = [];
    private string? _lastPlayed;
    private readonly IslandCards _cards = new(LiveActivities.Shared);
    private readonly PlayerPanel _players = new(PlayerChoice.Shared, SleepTimer.Shared, WindowsPlayers.Shared, NotificationApps.Name) { Keyboard = false };
    private readonly List<System.Windows.Controls.Button> _buttons = [];
    private bool _keyboard, _suppressed;
    private nint _back;
    private bool _open, _wantOpen, _settingVolume, _dragging;
    private DateTime _lastBattery;
    // The line being sung can replace the song's name in the pill (Settings: lyric line in the island).
    private Lyrics.Line[] _lyricLines = [];
    private string? _lyricKey, _lyricTitle, _lyricArtist;
    private bool _closed;
    private bool _songPlaying;
    private readonly SpotifyVolumeLink _spotify;

    public IslandWindow()
    {
        Services.MinimizeGuard.Watch(this, Center);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;
        Title = "Dockhaven Island";
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/Palettes/Dark.xaml", UriKind.Relative) });
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/SettingsControls.xaml", UriKind.Relative) });
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        Top = 4;

        var (bell, badge, count) = NotificationList.Bell(18, Glyph("", 15));
        _bell = bell;
        _badge = badge;
        _badgeText = count;
        var bellButton = Button(_bell, UiText.Get("NotificationsTitle"), () => NotificationCenter.Shared.ToggleFrom(_pill!));
        bellButton.Style = BareButton;

        var header = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        _song.MaxWidth = 170;
        _song.TextTrimming = TextTrimming.CharacterEllipsis;
        _song.Margin = new Thickness(12, 0, 0, 0);
        bellButton.Margin = new Thickness(12, 0, 0, 0);
        _battery.Margin = new Thickness(12, 0, 0, 0);
        _ramadan.Margin = new Thickness(12, 0, 0, 0);
        _ramadan.Visibility = Visibility.Collapsed;
        AutomationProperties.SetName(_ramadan, UiText.Get("RamadanTitle"));
        _moon.Margin = new Thickness(10, 0, 0, 0);
        _moon.VerticalAlignment = VerticalAlignment.Center;
        _moon.Visibility = Visibility.Collapsed;
        AutomationProperties.SetName(_moon, UiText.Get("QuietTitle"));
        foreach (UIElement item in new UIElement[] { _time, _ramadan, _bars, _monitor, _song, bellButton, _moon, _battery }) header.Children.Add(item);

        // Open panel: the player, the volume, the date.
        _now.TextTrimming = TextTrimming.CharacterEllipsis;
        _now.MaxWidth = 300;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(Button("", UiText.Get("MediaPrevious"), () => Media(s => s.TrySkipPreviousAsync())));
        var play = Button(_play, UiText.Get("MediaPlayPause"), () => Media(s => s.TryTogglePlayPauseAsync()));
        (play.Width, play.Height, play.Margin) = (44, 32, new Thickness(3, 0, 3, 0));
        buttons.Children.Add(play);
        buttons.Children.Add(Button("", UiText.Get("MediaNext"), () => Media(s => s.TrySkipNextAsync())));
        buttons.Children.Add(Button("\uE916", UiText.Get("PlayerPickerButton"), () => _players.Show(!_players.Shown)));
        var volumeRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        volumeRow.Children.Add(Glyph("", 15));
        volumeRow.Children.Add(new Border { Width = 8 });
        volumeRow.Children.Add(_volume);
        _spotify = new SpotifyVolumeLink(SpotifyVolume.Shared, () => _dragging, ShowSpotifyVolume, action => Dispatcher.BeginInvoke(action));
        NameVolume();
        _volume.Focusable = false;
        _volume.FocusVisualStyle = IslandCards.FocusRing;
        _volume.PreviewMouseLeftButtonDown += (_, _) => _dragging = true;
        _volume.PreviewMouseLeftButtonUp += (_, _) => { _dragging = false; FollowSpotify(); };
        _volume.ValueChanged += (_, e) =>
        {
            if (_settingVolume) return;
            if (_spotify.Level is not null) { _spotify.Move((float)(e.NewValue / 100)); return; }
            var level = (float)(e.NewValue / 100);
            _ = Task.Run(() => { using var endpoint = new AudioEndpoint(); endpoint.SetVolume(level); });
        };
        _date.HorizontalAlignment = HorizontalAlignment.Center;
        _date.Margin = new Thickness(0, 10, 0, 0);
        _date.Opacity = 0.65;
        _now.HorizontalAlignment = HorizontalAlignment.Center;
        _detail.Children.Add(_now);
        _detail.Children.Add(buttons);
        _detail.Children.Add(_players);
        _detail.Children.Add(volumeRow);
        _detail.Children.Add(_monitorDetail);
        _dua.HorizontalAlignment = HorizontalAlignment.Center;
        _dua.TextWrapping = TextWrapping.Wrap;
        _dua.MaxWidth = 300;
        _dua.Margin = new Thickness(0, 8, 0, 0);
        _dua.Visibility = Visibility.Collapsed;
        _detail.Children.Add(_dua);
        _detail.Children.Add(_date);

        var stack = new StackPanel { MinWidth = 200 };
        stack.Children.Add(header);
        stack.Children.Add(_cards);
        stack.Children.Add(_detail);
        _pill = new Border
        {
            Margin = new Thickness(16, 2, 16, 18),
            Padding = new Thickness(18, 7, 18, 7),
            CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x0B, 0x0B, 0x0E)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            // The shadow is drawn once: as an effect of the pill it was blurred again for every frame of the sound bars.
            Child = new Grid { Children = { new SurfaceShadow { Margin = new Thickness(-19, -8, -19, -8), CornerRadius = new CornerRadius(20), Blur = 16, Strength = 0.45 }, stack } }
        };
        Content = _pill;
        KeyboardNavigation.SetTabNavigation(_pill, KeyboardNavigationMode.Cycle);
        PreviewKeyDown += (_, e) =>
        {
            if (!_keyboard || !LeavesKeyboard(e.Key, e.SystemKey)) return;
            e.Handled = true;
            LeaveKeyboard(restore: true);
        };
        Deactivated += (_, _) => LeaveKeyboard(restore: false);
        Foreground = Brushes.White;

        _pill.MouseEnter += (_, _) => { _wantOpen = true; _hover.Start(); };
        _pill.MouseLeave += (_, _) => { _wantOpen = false; _hover.Interval = TimeSpan.FromMilliseconds(650); _hover.Start(); };
        _pill.MouseLeftButtonUp += (_, _) => { _wantOpen = !_open; _hover.Interval = TimeSpan.FromMilliseconds(1); _hover.Start(); };
        _hover.Tick += (_, _) =>
        {
            _hover.Stop();
            _hover.Interval = TimeSpan.FromMilliseconds(220);
            if (_wantOpen != _open && !((_dragging || _keyboard) && !_wantOpen)) SetOpen(_wantOpen);
        };
        _tick.Tick += (_, _) => { if (!SessionPause.Paused) { Update(); ShowLyricLine(); _cards.Tick(); Visualize(); ShowSystemMonitor(); } };
        SizeChanged += (_, _) => Center();
        SourceInitialized += (_, _) => NoActivate();
        _cards.NoCardLeft = () => _buttons.FirstOrDefault(b => b.IsVisible)?.Focus();
        StartActivities();
        Loaded += (_, _) => { Update(); if (!_suppressed) _tick.Start(); StartMedia(); NotificationFeed.Shared.Changed += Bell; Bell(); LiveActivities.Shared.Turn(true); };
        Closed += (_, _) =>
        {
            _closed = true;
            Visualize(); // ends the capture
            ShowSystemMonitor(); // and the sampling
            _tick.Stop();
            _hover.Stop();
            _cards.Detach(); // before the service goes off, so that nothing is announced as ended
            LiveActivities.Shared.Turn(false);
            _players.Show(false);
            _spotify.Show(false);
            PlayerChoice.Shared.Changed -= Attach;
            NotificationFeed.Shared.Changed -= Bell;
            if (_manager is not null)
            {
                _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
                _manager.SessionsChanged -= OnSessionsChanged;
            }
            _manager = null;
            Watch([]);
            Detach();
        };
    }

    private static TextBlock Label(double size, FontWeight weight) => new()
    { FontSize = size, FontWeight = weight, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };

    private static TextBlock Glyph(string text, double size) => new()
    { Text = text, FontFamily = Icons, FontSize = size, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

    private static readonly Style PillButton = (Style)XamlReader.Parse(
        "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>" +
        "<Setter Property='Background' Value='#24FFFFFF'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Template'><Setter.Value>" +
        "<ControlTemplate TargetType='Button'><Border x:Name='Surface' Background='{TemplateBinding Background}' CornerRadius='16'>" +
        "<ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border><ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='#44FFFFFF'/></Trigger>" +
        "</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>");

    // The bell in the header: a button for the keyboard and Narrator that looks like the icon alone.
    private static readonly Style BareButton = (Style)XamlReader.Parse(
        "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>" +
        "<Setter Property='Cursor' Value='Hand'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>" +
        "<Border Background='Transparent'><ContentPresenter/></Border></ControlTemplate></Setter.Value></Setter></Style>");

    private System.Windows.Controls.Button Button(string glyph, string name, Action click)
    {
        var button = Button(Glyph(glyph, 16), name, click);
        (button.Width, button.Height, button.Margin) = (44, 32, new Thickness(3, 0, 3, 0));
        return button;
    }

    private System.Windows.Controls.Button Button(UIElement content, string name, Action click)
    {
        var button = new System.Windows.Controls.Button { Content = content, Style = PillButton, Focusable = false, FocusVisualStyle = IslandCards.FocusRing };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => click();
        _buttons.Add(button);
        return button;
    }

    private void Center()
    {
        var area = SystemParameters.WorkArea;
        Left = SystemParameters.PrimaryScreenWidth / 2 - ActualWidth / 2;
    }

    // Keep the click from taking focus away from the app being used.
    private void NoActivate(bool on = true)
    {
        var handle = new WindowInteropHelper(this).Handle;
        const int style = -20, noActivate = 0x08000000, toolWindow = 0x80;
        var now = GetWindowLong(handle, style) | toolWindow;
        SetWindowLong(handle, style, on ? now | noActivate : now & ~noActivate);
    }

    // ---- Keyboard ----------------------------------------------------------------------------

    /// <summary>Opens the panel and puts the keyboard on the first card. <paramref name="back"/> is the window Esc returns to.</summary>
    internal bool TakeKeyboard(nint back)
    {
        if (!IsVisible) return false;
        _back = back;
        SetKeyboard(true);
        SetOpen(true);
        Activate();
        SetForegroundWindow(new WindowInteropHelper(this).Handle);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (_keyboard && !_cards.FocusFirst()) _buttons.FirstOrDefault(b => b.IsVisible)?.Focus();
        });
        return true;
    }

    /// <summary>While the keyboard is in the island: the window it goes back to. 0 otherwise.</summary>
    internal nint KeyboardBack => _keyboard ? _back : 0;

    /// <summary>Esc leaves the island. So does Alt+F4, which would otherwise close it while its switch stays on.</summary>
    internal static bool LeavesKeyboard(Key key, Key systemKey) => key == Key.Escape || key == Key.System && systemKey == Key.F4;

    private void LeaveKeyboard(bool restore)
    {
        if (!_keyboard) return;
        Keyboard.ClearFocus();
        SetKeyboard(false);
        if (!_pill.IsMouseOver) SetOpen(false);
        if (restore && _back != 0) SetForegroundWindow(_back);
        _back = 0;
    }

    private void SetKeyboard(bool on)
    {
        _keyboard = on;
        NoActivate(!on);
        _cards.Keyboard = on;
        foreach (var button in _buttons) button.Focusable = on;
        _volume.Focusable = on;
        _players.Keyboard = on;
    }

    /// <summary>A full-screen app owns the screen: the island leaves it and stops ticking.</summary>
    internal void SetSuppressed(bool suppressed)
    {
        if (_suppressed == suppressed || _closed) return;
        _suppressed = suppressed;
        _cards.Hidden = suppressed;
        WatchWhileSeen();
        if (suppressed)
        {
            LeaveKeyboard(restore: false);
            _players.Show(false);
            _tick.Stop();
            _hover.Stop();
            Hide();
            return;
        }
        Show();
        Update();
        _cards.Tick();
        _tick.Start();
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint hwnd, int index, int value);

    private void SetOpen(bool open)
    {
        _open = open;
        _spotify.Show(open);
        _cards.Open = open;
        _detail.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (!open) _players.Show(false);
        ShowSystemMonitor(); // the open panel reads more
        if (open)
        {
            _detail.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
            _ = ReadVolume();
            _ = Refresh();
        }
    }

    private async Task ReadVolume()
    {
        ShowWindowsVolume(await AudioEndpoint.ReadInBackgroundAsync());
    }

    private void ShowWindowsVolume(AudioEndpoint.State? state)
    {
        if (state is null || _dragging || _spotify.Level is not null) return;
        _settingVolume = true;
        _volume.Value = state.Muted ? 0 : state.Volume * 100;
        _settingVolume = false;
        _volume.IsEnabled = true;
    }

    // The slider is Spotify's own while Spotify is the player: asked only while the panel is open.
    private void FollowSpotify()
    {
        if (_open && !SessionPause.Paused) _ = _spotify.Refresh(_session is { } session ? MediaSessions.PlayerId(session) : null);
    }

    private void ShowSpotifyVolume()
    {
        NameVolume();
        if (_spotify.Level is not { } level)
        {
            // It still shows Spotify's level: off until the computer's is there, or a held key would set that one.
            _volume.IsEnabled = false;
            _ = ReadVolume();
            return;
        }
        _settingVolume = true;
        _volume.Value = level * 100;
        _settingVolume = false;
        _volume.IsEnabled = true;
    }

    // The island has no label under the slider: its tip and its screen reader name say which volume it moves.
    private void NameVolume()
    {
        var name = UiText.Get(_spotify.Level is null ? "MediaSystemVolume" : "MediaSpotifyVolume");
        _volume.ToolTip = name;
        AutomationProperties.SetName(_volume, name);
    }

    private void Update()
    {
        var now = DateTime.Now;
        _time.Text = now.ToString(_app.Prefs.Hour12 ? "h:mm tt" : "HH:mm", CultureInfo.CurrentCulture);
        if (_open) _date.Text = now.ToString("dddd, d MMMM", CultureInfo.CurrentCulture);
        ShowRamadan(now);
        _moon.Visibility = Dockhaven.Services.Notifications.QuietMode.IsChosen(NotificationCenter.Settings(), now) ? Visibility.Visible : Visibility.Collapsed;
        if ((now - _lastBattery).TotalSeconds < 30) return;
        _lastBattery = now;
        var battery = BatteryStatus.Read();
        _battery.Visibility = battery is null ? Visibility.Collapsed : Visibility.Visible;
        if (battery is not null) _battery.Text = (battery.Charging ? "⚡ " : "") + battery.Percent + "%";
    }


    private void ShowRamadan(DateTime now)
    {
        var state = RamadanHost.Shared.Current(_app, now);
        _ramadan.Visibility = state is null ? Visibility.Collapsed : Visibility.Visible;
        if (state is null) { _dua.Visibility = Visibility.Collapsed; return; }
        _ramadan.Text = RamadanHost.Line(state);
        _dua.Text = _app.Prefs.RamadanDua;
        _dua.Visibility = _open && _dua.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Bell() => NotificationList.SetBadge(_badge, _badgeText, NotificationFeed.Shared.UnreadCount);

    // ---- What is playing ---------------------------------------------------------------------

    private async void StartMedia()
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_closed) return; // switched off while the manager was being asked for
            _manager = manager;
            manager.CurrentSessionChanged += OnCurrentSessionChanged;
            manager.SessionsChanged += OnSessionsChanged;
            PlayerChoice.Shared.Changed += Attach;
            Attach();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { _song.Text = ""; }
    }

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, object args) => Dispatcher.BeginInvoke(Attach);

    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, object args) => Dispatcher.BeginInvoke(Attach);

    private void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession sender, object args) => Dispatcher.BeginInvoke(Attach);

    /// <summary>Follows the same player as the music card: <see cref="MediaSessions.Choose"/>, not only Windows' own choice.</summary>
    private void Attach()
    {
        if (_closed || _manager is null) return;
        GlobalSystemMediaTransportControlsSession? session;
        try
        {
            var all = _manager.GetSessions().ToList();
            Watch(all);
            session = MediaSessions.Choose(_manager.GetCurrentSession(), all, _lastPlayed);
        }
        catch (COMException) { session = null; }
        if (!ReferenceEquals(session, _session))
        {
            Detach();
            _session = session;
            if (session is not null) session.MediaPropertiesChanged += Changed;
        }
        _ = Refresh();
    }

    // Every player is watched: one that starts or stops can move the island to it.
    private void Watch(List<GlobalSystemMediaTransportControlsSession> sessions)
    {
        if (_watched.SequenceEqual(sessions)) return;
        foreach (var old in _watched) old.PlaybackInfoChanged -= OnPlaybackChanged;
        _watched.Clear();
        foreach (var session in sessions)
        {
            session.PlaybackInfoChanged += OnPlaybackChanged;
            _watched.Add(session);
        }
    }

    private void Detach()
    {
        if (_session is null) return;
        _session.MediaPropertiesChanged -= Changed;
        _session = null;
    }

    private void Changed(GlobalSystemMediaTransportControlsSession sender, object args) => Dispatcher.BeginInvoke(() => _ = Refresh());

    private async Task Refresh()
    {
        var session = _session;
        FollowSpotify();
        if (session is null) { Show("", UiNothing()); ShowPlaying("", false); return; }
        try
        {
            var props = await session.TryGetMediaPropertiesAsync();
            if (_closed || !ReferenceEquals(session, _session)) return;
            var playing = session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            if (playing) _lastPlayed = MediaSessions.PlayerId(session);
            var title = string.IsNullOrWhiteSpace(props.Title) ? UiNothing() : props.Title + (string.IsNullOrWhiteSpace(props.Artist) ? "" : " · " + props.Artist);
            _play.Text = playing ? "" : "";
            Show(playing && !string.IsNullOrWhiteSpace(props.Title) ? "♪ " + props.Title : "", title);
            ShowPlaying(string.IsNullOrWhiteSpace(props.Title) ? "" : title, playing);
            if (WantsLyricLine && !string.IsNullOrWhiteSpace(props.Title)) await LoadLyricLines(session, props.Title, props.Artist ?? "", props.AlbumTitle ?? "");
            else { _lyricLines = []; _lyricKey = null; }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { Show("", UiNothing()); ShowPlaying("", false); }
    }

    private static bool WantsLyricLine => Lyrics.Enabled && (Application.Current as App)?.FeaturePreferences.Current.IslandLyric == true;

    private async Task LoadLyricLines(GlobalSystemMediaTransportControlsSession session, string title, string artist, string album)
    {
        if (!WantsLyricLine || string.IsNullOrWhiteSpace(title)) { _lyricLines = []; _lyricKey = null; return; }
        var key = $"{title}|{artist}|{album}";
        if (key == _lyricKey) return;
        _lyricKey = key;
        (_lyricTitle, _lyricArtist) = (title, artist);
        _lyricLines = [];
        var lines = await Lyrics.FindAsync(title, artist, album, LyricClock.Length(session), session.SourceAppUserModelId);
        if (_closed || key != _lyricKey) return;
        _lyricLines = lines;
        if (lines.Length == 0) _lyricKey = null; // try again next time (it may only have been the network; a "no lyrics" answer is kept, so no request goes out)
    }

    /// <summary>With the option on, the pill shows the line being sung instead of the song's name.</summary>
    private void ShowLyricLine()
    {
        if (!_songPlaying || _session is null || _lyricLines.Length == 0 || _lyricLines[0].Seconds < 0 || !WantsLyricLine) return;
        var index = Lyrics.IndexAt(_lyricLines, LyricClock.LineTime(LyricClock.Now(_session), LyricOffsets.Get(_lyricTitle ?? "", _lyricArtist ?? "")));
        if (index >= 0 && _lyricLines[index].Text.Length > 0) _song.Text = "♪ " + _lyricLines[index].Text;
    }

    private string UiNothing() => _app.T("Nothing playing", "لا شيء قيد التشغيل");

    private void Show(string pill, string panel)
    {
        _song.Text = pill;
        _now.Text = panel;
        ShowSongOnce();
    }

    private async void Media(Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> command)
    {
        try { if (_session is not null) await command(_session); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { }
    }
}
