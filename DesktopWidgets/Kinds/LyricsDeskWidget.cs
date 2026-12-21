using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven.DesktopWidgets.Kinds;

internal sealed class LyricsDeskWidget : DeskWidget
{
    private TextBlock _title = null!;
    private Grid _header = null!;
    private ContentControl _art = null!;
    private (string Title, ImageSource? Art)? _shown;
    private StackPanel _body = null!;
    private Lyrics.Line[] _lines = [];
    private (string Title, string Artist, string Album)? _song;
    private int _request, _active = -1;
    private bool _attached, _listening;
    private double _offset;
    private DispatcherTimer? _timer;

    // The widget keeps its own timer, and only while it is on screen AND lyrics are on: the host starts its timer from this
    // property only when the widget goes live, so a switch of the lyrics setting is followed in SettingsChanged instead.
    public override TimeSpan? Interval => null;

    public override FrameworkElement Build()
    {
        _request++;
        _song = null;
        _shown = null;
        _lines = [];
        _active = -1;
        _title = new TextBlock { Text = UiText.Get("MediaLyrics"), FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis };
        _body = new StackPanel();
        _art = new ContentControl { Margin = new Thickness(0, 0, 8, 0), Visibility = Visibility.Collapsed };
        _header = DeskUi.Grid(columns: "Auto,*");
        _header.Children.Add(_art);
        _header.Children.Add(DeskUi.At(_title, 0, 1));
        _title.VerticalAlignment = VerticalAlignment.Center;
        ShowStatus(UiText.Get("MediaLyricsNone"));
        var root = new DockPanel();
        DockPanel.SetDock(_header, Dock.Top);
        root.Children.Add(_header);
        root.Children.Add(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 6, 0, 0) });
        return root;
    }

    protected override void OnAttach()
    {
        _attached = true;
        Sync();
    }

    protected override void OnDetach()
    {
        _attached = false;
        Sync();
        Reset();
    }

    /// <summary>The lyrics setting changed (the dock calls this after it applies the settings): start or stop listening.</summary>
    public override void SettingsChanged() => Sync();

    /// <summary>Listening (the media subscription and the timer) exists only while the widget is shown and lyrics are on.</summary>
    private void Sync()
    {
        var want = _attached && Lyrics.Enabled;
        if (want == _listening) return;
        _listening = want;
        if (want)
        {
            MediaHub.Instance.Subscribe(Tick);
            _timer ??= new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
            _timer.Tick -= TimerTick;
            _timer.Tick += TimerTick;
            _timer.Start();
            Tick();
        }
        else
        {
            MediaHub.Instance.Unsubscribe(Tick);
            _timer?.Stop();
            Reset();
        }
    }

    private void TimerTick(object? sender, EventArgs e) => Tick();

    private void Reset()
    {
        _request++;
        _song = null;
        _lines = [];
        _active = -1;
        if (_body is not null) ShowStatus(UiText.Get("MediaLyricsNone"));
    }

    public override void Tick()
    {
        if (!_listening) return;
        var hub = MediaHub.Instance;
        var current = (hub.Title, hub.HasMedia ? hub.Art : null);
        if (_shown != current)
        {
            _shown = current;
            _title.Text = hub.Title.Length > 0 ? hub.Title : UiText.Get("MediaLyrics");
            _title.ToolTip = _title.Text;
            _art.Visibility = hub.HasMedia ? Visibility.Visible : Visibility.Collapsed;
            _art.Content = hub.HasMedia ? MusicWidget.Art(hub.Art, 36, 6) : null;
            if (hub.HasMedia) Desk.FadeMedia(_header);
        }
        if (!hub.HasMedia || hub.Title.Length == 0)
        {
            if (_song is not null)
            {
                _song = null;
                _request++;
                _lines = [];
                _active = -1;
                ShowStatus(UiText.Get("MediaLyricsNone"));
            }
            return;
        }

        var song = (hub.Title, hub.Artist, hub.Album);
        if (_song != song)
        {
            _song = song;
            _lines = [];
            _active = -1;
            _offset = LyricOffsets.Get(hub.Title, hub.Artist);
            ShowStatus(UiText.Get("MediaLyricsSearching"));
            _ = ReadAsync(song, hub.Duration.TotalSeconds, hub.App, ++_request);
        }

        // MediaHub.LivePosition stops moving while paused and follows a seek, so the line follows both.
        var index = Lyrics.IndexAt(_lines, LyricClock.LineTime(hub.LivePosition.TotalSeconds, _offset, lead: 0.4));
        if (index == _active) return;
        if (_active >= 0 && _active < _body.Children.Count) ((TextBlock)_body.Children[_active]).FontWeight = FontWeights.Normal;
        _active = index;
        if (index >= 0 && index < _body.Children.Count)
        {
            var line = (TextBlock)_body.Children[index];
            line.FontWeight = FontWeights.Bold;
            line.BringIntoView();
        }
    }

    private async Task ReadAsync((string Title, string Artist, string Album) song, double seconds, string player, int request)
    {
        var result = await Lyrics.LookupAsync(song.Title, song.Artist, song.Album, seconds, player);
        if (request != _request || !_listening) return;
        _lines = result.Lines;
        _body.Children.Clear();
        foreach (var line in result.Lines) _body.Children.Add(new TextBlock { Text = line.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 3) });
        if (result.Status == Lyrics.Status.Instrumental) ShowStatus(UiText.Get("LyricsInstrumental"));
        else if (result.Lines.Length == 0) ShowStatus(UiText.Get("MediaLyricsNone"));
        _active = -1;
        Tick();
    }

    private void ShowStatus(string message)
    {
        _body.Children.Clear();
        _body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Opacity = 0.7 });
    }

    public override void Dispose()
    {
        _attached = false;
        Sync();
        base.Dispose();
    }
}

internal sealed class UptimeWidget : DeskWidget
{
    private TextBlock _value = null!;
    public override TimeSpan? Interval => TimeSpan.FromSeconds(30);

    public override FrameworkElement Build()
    {
        _value = new TextBlock { FontSize = 17, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
        Tick();
        var root = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        root.Children.Add(new TextBlock { Text = Desk.L("Çalışma süresi", "Uptime", "مدة التشغيل"), Opacity = 0.7 });
        root.Children.Add(_value);
        return root;
    }

    public override void Tick()
    {
        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        _value.Text = string.Format(UiText.Get("SysUptime"), uptime.Days, uptime.Hours, uptime.Minutes);
    }
}
