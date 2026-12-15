using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>Up to three cities' local time with the difference to here; the card offers 16 favourites and searches 34,000 cities offline.</summary>
public sealed class WorldClockWidget : DockWidget
{
    private const int MaxCities = 3;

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

    public override void ApplySettings(WidgetSettings settings)
    {
        var keys = settings.WorldClocks is { Count: > 0 } chosen ? chosen.Where(k => WorldCities.Resolve(k) is not null).Take(MaxCities).ToList() : Defaults.ToList();
        if (keys.Count == 0) keys = Defaults.ToList();
        if (keys.SequenceEqual(_keys)) return;
        _keys = keys;
        Render();
        if (_popup.IsOpen) Build();
    }

    internal static string CityName((string Key, string Tr, string En, string Ar, string Zone) city) =>
        DesktopWidgets.Desk.L(city.Tr, city.En, city.Ar);

    internal static string CityName(WorldCities.City city) => city.Name;

    private static DateTime? TimeIn(string zone)
    {
        try { return TimeZoneInfo.ConvertTime(DateTime.Now, TimeZoneInfo.FindSystemTimeZoneById(zone)); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { return null; }
    }

    private static string Offset(DateTime there)
    {
        var hours = Math.Round((there - DateTime.Now).TotalHours * 2) / 2;
        return hours == 0 ? "±0" : (hours > 0 ? "+" : "−") + Math.Abs(hours).ToString("0.#", CultureInfo.InvariantCulture);
    }

    private void Render()
    {
        _rows.Children.Clear();
        foreach (var key in _keys.Take(MaxCities))
        {
            if (WorldCities.Resolve(key) is not { } city || TimeIn(city.Zone) is not { } time) continue;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var name = Ui.Text(CityName(city), 10, brushKey: "TextSecondary");
            name.Width = 64;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            var clock = Ui.Text(Dockhaven.Services.TimeFormat.Short(time), 10.5, FontWeights.SemiBold);
            clock.Width = Dockhaven.Services.TimeFormat.Use12 ? 64 : 34;
            var diff = Ui.Text(Offset(time), 9.5, brushKey: "TextSecondary");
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
    }

    private void Build()
    {
        var root = new StackPanel();
        root.Children.Add(Ui.Header(UiText.Get("WorldClockTitle"), () => _popup.Close()));
        var hint = Ui.Text(UiText.Format("WorldClockHint", MaxCities), 11, brushKey: "TextSecondary");
        hint.Margin = new Thickness(0, 0, 0, 8);
        root.Children.Add(hint);

        // Type any city: the answers come from the list inside the app (no network), a moment after the last key.
        var search = new TextBox { Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(8, 5, 8, 5), MaxLength = 40 };
        search.SetResourceReference(FrameworkElement.StyleProperty, "WidgetTextBox");
        System.Windows.Automation.AutomationProperties.SetName(search, UiText.Get("WorldClockSearch"));
        System.Windows.Automation.AutomationProperties.SetHelpText(search, UiText.Get("WorldClockSearchHelp"));
        search.ToolTip = UiText.Get("WorldClockSearchHelp");
        var results = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
        var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(150) };
        var generation = 0;
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            var mine = ++generation;
            var typed = search.Text;
            var matches = await Task.Run(() => WorldCities.Search(typed));
            if (mine != generation || !_popup.IsOpen) return;
            results.Children.Clear();
            foreach (var city in matches) results.Children.Add(ResultRow(city));
            if (matches.Count == 0 && typed.Trim().Length >= 2) results.Children.Add(Ui.Text(UiText.Get("WorldClockNoCity"), 11, brushKey: "TextSecondary"));
        };
        search.TextChanged += (_, _) => { timer.Stop(); timer.Start(); };
        _popup.Closed += (_, _) => timer.Stop();
        root.Children.Add(search);
        root.Children.Add(results);

        // The chosen cities first (so any can be taken off), then the 16 favourites. Three tiles fill the card exactly.
        var grid = new WrapPanel { Width = 340, Margin = new Thickness(-2, 0, -2, 0) };
        var tiles = _keys.Select(WorldCities.Resolve).OfType<WorldCities.City>()
            .Concat(Cities.Where(city => !_keys.Contains(city.Key)).Select(city => new WorldCities.City(city.Key, city.Tr, city.En, city.Ar, city.Zone)));
        foreach (var city in tiles)
        {
            var chosen = _keys.Contains(city.Key);
            var time = TimeIn(city.Zone);
            var content = new StackPanel();
            var name = Ui.Text(CityName(city), 11.5, FontWeights.SemiBold);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            content.Children.Add(name);
            content.Children.Add(Ui.Text(time is { } t ? $"{Dockhaven.Services.TimeFormat.Short(t)} · {Offset(t)}" : "–", 10.5, brushKey: "TextSecondary"));
            var button = new Button { Content = content, Width = 340 / 3.0 - 4, Height = 46, Margin = new Thickness(2), HorizontalContentAlignment = HorizontalAlignment.Left };
            button.SetResourceReference(FrameworkElement.StyleProperty, "WidgetTileButton");
            button.Height = 46;
            if (chosen) button.SetResourceReference(Control.BorderBrushProperty, "WidgetAccent");
            System.Windows.Automation.AutomationProperties.SetName(button, CityName(city));
            button.Click += (_, _) => Toggle(city.Key);
            grid.Children.Add(button);
        }
        root.Children.Add(grid);
        _popup.SetContent(root, 370);
    }

    private FrameworkElement ResultRow(WorldCities.City city)
    {
        var chosen = _keys.Contains(city.Key);
        var time = TimeIn(city.Zone);
        var line = new DockPanel();
        var clock = Ui.Text(time is { } t ? $"{Dockhaven.Services.TimeFormat.Short(t)} · {Offset(t)}" : "–", 10.5, brushKey: "TextSecondary");
        clock.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(clock, Dock.Right);
        line.Children.Add(clock);
        var name = Ui.Text(WorldCities.Describe(city), 11.5, chosen ? FontWeights.SemiBold : FontWeights.Normal);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        line.Children.Add(name);
        var button = new Button { Content = line, Height = 30, Margin = new Thickness(0, 1, 0, 1), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        button.SetResourceReference(FrameworkElement.StyleProperty, "WidgetTileButton");
        if (chosen) button.SetResourceReference(Control.BorderBrushProperty, "WidgetAccent");
        System.Windows.Automation.AutomationProperties.SetName(button, WorldCities.Describe(city));
        button.Click += (_, _) => Toggle(city.Key);
        return button;
    }

    /// <summary>Adds the city (the oldest of three makes room) or takes it off; the last one cannot be removed.</summary>
    private void Toggle(string key)
    {
        var keys = _keys.ToList();
        if (keys.Contains(key)) keys.Remove(key);
        else
        {
            if (keys.Count >= MaxCities) keys.RemoveAt(0);
            keys.Add(key);
        }
        if (keys.Count == 0) return;
        UpdateSettings(s => s with { WorldClocks = keys });
    }
}
