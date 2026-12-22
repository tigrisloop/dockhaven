using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>Up to three cities' local time with the difference to here; the card offers 16 favourites and searches every city (<see cref="WorldCityEditor"/>).</summary>
public sealed class WorldClockWidget : DockWidget
{
    internal const int MaxCities = 3;

    // Key → (Turkish name, English name, Windows time zone id)
    internal static readonly (string Key, string Tr, string En, string Ar, string Zone)[] Cities =
    [
        ("newyork", "New York", "New York", "نيويورك", "Eastern Standard Time"),
        ("losangeles", "Los Angeles", "Los Angeles", "لوس أنجلوس", "Pacific Standard Time"),
        ("chicago", "Chicago", "Chicago", "شيكاغو", "Central Standard Time"),
        ("saopaulo", "São Paulo", "São Paulo", "ساو باولو", "E. South America Standard Time"),
        ("london", "Londra", "London", "لندن", "GMT Standard Time"),
        ("paris", "Paris", "Paris", "باريس", "Romance Standard Time"),
        ("berlin", "Berlin", "Berlin", "برلين", "W. Europe Standard Time"),
        ("istanbul", "İstanbul", "Istanbul", "إسطنبول", "Turkey Standard Time"),
        ("moscow", "Moskova", "Moscow", "موسكو", "Russian Standard Time"),
        ("dubai", "Dubai", "Dubai", "دبي", "Arabian Standard Time"),
        ("baku", "Bakü", "Baku", "باكو", "Azerbaijan Standard Time"),
        ("tashkent", "Taşkent", "Tashkent", "طشقند", "West Asia Standard Time"),
        ("delhi", "Delhi", "Delhi", "دلهي", "India Standard Time"),
        ("beijing", "Pekin", "Beijing", "بكين", "China Standard Time"),
        ("tokyo", "Tokyo", "Tokyo", "طوكيو", "Tokyo Standard Time"),
        ("sydney", "Sidney", "Sydney", "سيدني", "AUS Eastern Standard Time")
    ];

    internal static readonly string[] Defaults = ["newyork", "london", "tokyo"];
    private readonly Button _tile;
    private readonly WidgetPopup _popup;
    private readonly StackPanel _rows = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _timer;
    private IReadOnlyList<string> _keys = Defaults;
    private WorldCityEditor? _editor;

    public WorldClockWidget()
    {
        _tile = Ui.Tile(_rows, (_, _) => Toggle(), 10);
        _popup = new WidgetPopup(_tile);
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) };
        _timer.Tick += (_, _) => Render();
        UiText.Current.PropertyChanged += (_, _) => Render();
    }

    public override string Id => WidgetIds.WorldClock;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();

    public override void Start()
    {
        Render();
        _timer.Start();
    }

    public override void Stop()
    {
        _timer.Stop();
        _popup.Close();
    }

    public override void SetLive(bool live)
    {
        if (!live)
        {
            _timer.Stop();
            return;
        }
        Render();
        _timer.Start();
    }

    /// <summary>The saved cities that still resolve; the defaults when there are none.</summary>
    internal static List<string> Chosen(WidgetSettings settings)
    {
        var keys = (settings.WorldClocks ?? []).Where(k => WorldCities.Resolve(k) is not null).Take(MaxCities).ToList();
        return keys.Count > 0 ? keys : Defaults.ToList();
    }

    public override void ApplySettings(WidgetSettings settings)
    {
        var keys = Chosen(settings);
        if (keys.SequenceEqual(_keys)) return;
        _keys = keys;
        Render();
        _editor?.Refresh();
    }

    internal static string CityName((string Key, string Tr, string En, string Ar, string Zone) city) =>
        DesktopWidgets.Desk.L(city.Tr, city.En, city.Ar);

    internal static string CityName(WorldCities.City city) => city.Name;

    private void Render()
    {
        _rows.Children.Clear();
        foreach (var key in _keys.Take(MaxCities))
        {
            if (WorldCities.Resolve(key) is not { } city || WorldCities.TimeIn(city.Zone, DateTimeOffset.Now) is not { } time) continue;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var name = Ui.Text(CityName(city), 10, brushKey: "TextSecondary");
            name.Width = 64;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            var clock = Ui.Text(Dockhaven.Services.TimeFormat.Short(time), 10.5, FontWeights.SemiBold);
            clock.Width = Dockhaven.Services.TimeFormat.Use12 ? 64 : 34;
            var diff = Ui.Text("\u200E" + WorldCities.Offset(city.Zone, DateTimeOffset.Now), 9.5, brushKey: "TextSecondary");
            row.Children.Add(name);
            row.Children.Add(clock);
            row.Children.Add(diff);
            _rows.Children.Add(row);
        }
    }

    private void Toggle()
    {
        if (!_popup.IsOpen) Build();
        _popup.Toggle();
        if (_popup.IsOpen && _editor is not null) _popup.FocusInput(_editor.SearchBox);
    }

    private void Build()
    {
        var root = new StackPanel();
        root.Children.Add(Ui.Header(UiText.Get("WorldClockTitle"), () => _popup.Close()));
        var hint = Ui.Text(UiText.Format("WorldClockHintOrder", MaxCities), 11, brushKey: "TextSecondary");
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(0, 0, 0, 8);
        root.Children.Add(hint);
        _editor = new WorldCityEditor(() => _keys, keys => UpdateSettings(s => s with { WorldClocks = keys }), MaxCities) { Width = 340 };
        root.Children.Add(_editor);
        _popup.SetContent(root, 370);
    }
}
