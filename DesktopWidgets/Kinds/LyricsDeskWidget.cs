using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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

    public override TimeSpan? Interval => TimeSpan.FromMilliseconds(350);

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
        MediaHub.Instance.Subscribe(Tick);
        Tick();
    }

    protected override void OnDetach()
    {
        MediaHub.Instance.Unsubscribe(Tick);
        _request++;
        _song = null;
        _lines = [];
        _active = -1;
        ShowStatus(UiText.Get("MediaLyricsNone"));
    }

    public override void Tick()
    {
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
        if (!Lyrics.Enabled || !hub.HasMedia || hub.Title.Length == 0)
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
            ShowStatus(UiText.Get("MediaLyricsSearching"));
            _ = ReadAsync(song, hub.Duration.TotalSeconds, ++_request);
        }

        var index = Lyrics.IndexAt(_lines, hub.LivePosition.TotalSeconds + 0.4);
        if (index == _active) return;
        if (_active >= 0) ((TextBlock)_body.Children[_active]).FontWeight = FontWeights.Normal;
        _active = index;
        if (index >= 0)
        {
            var line = (TextBlock)_body.Children[index];
            line.FontWeight = FontWeights.Bold;
            line.BringIntoView();
        }
    }

    private async Task ReadAsync((string Title, string Artist, string Album) song, double seconds, int request)
    {
        var lines = await Lyrics.FindAsync(song.Title, song.Artist, song.Album, seconds);
        if (request != _request) return;
        _lines = lines;
        _body.Children.Clear();
        foreach (var line in lines) _body.Children.Add(new TextBlock { Text = line.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 3) });
        if (lines.Length == 0) ShowStatus(UiText.Get("MediaLyricsNone"));
        Tick();
    }

    private void ShowStatus(string message)
    {
        _body.Children.Clear();
        _body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Opacity = 0.7 });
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
