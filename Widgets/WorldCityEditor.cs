using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// Search any city and keep a chosen list: used by the world clock card and by Settings. The built-in list answers first; what
/// was typed is sent to Open-Meteo's geocoder only when the list has no good match, or when "search online" is pressed (a small
/// place can share the start of its name with a listed city). Nothing runs until something is typed.
/// With room for one city it is a plain picker (no reorder buttons).
/// </summary>
internal sealed class WorldCityEditor : StackPanel
{
    private readonly Func<IReadOnlyList<string>> _chosen;
    private readonly Action<List<string>> _save;
    private readonly int _max;
    private readonly StackPanel _results = new();
    private readonly StackPanel _lists = new();
    private readonly TextBlock _status = Ui.Text("", 11, brushKey: "TextSecondary");
    private readonly DispatcherTimer _debounce = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(150) };
    private CancellationTokenSource? _search;
    private string _shownFor = "";   // the text the rows on screen answer

    /// <summary>The online search (tests replace it, so they never touch the network).</summary>
    internal Func<string, string, CancellationToken, Task<List<CitySearch.OnlinePlace>>> Online { get; set; } = CitySearch.SearchPlacesAsync;

    internal TextBox SearchBox { get; } = new() { MaxLength = 60, Margin = new Thickness(0, 0, 0, 6) };

    internal WorldCityEditor(Func<IReadOnlyList<string>> chosen, Action<List<string>> save, int max)
    {
        (_chosen, _save, _max) = (chosen, save, max);
        SearchBox.SetResourceReference(StyleProperty, "WidgetTextBox");
        SearchBox.Tag = UiText.Get("WorldClockFind");   // the style shows it while the box is empty
        SearchBox.ToolTip = UiText.Get("WorldClockFindHelp");
        AutomationProperties.SetName(SearchBox, UiText.Get("WorldClockFind"));
        AutomationProperties.SetHelpText(SearchBox, UiText.Get("WorldClockFindHelp"));
        _status.TextWrapping = TextWrapping.Wrap;
        _status.Visibility = Visibility.Collapsed;
        Children.Add(SearchBox);
        Children.Add(_status);
        Children.Add(new ScrollViewer { Content = _results, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Children.Add(_lists);
        _debounce.Tick += (_, _) => { _debounce.Stop(); _ = SearchAsync(SearchBox.Text); };
        SearchBox.TextChanged += (_, _) =>
        {
            _search?.Cancel();
            _debounce.Stop();
            if (SearchBox.Text.Trim().Length >= 2) _debounce.Start();
            else Show([], null);
        };
        SearchBox.PreviewKeyDown += (_, e) =>
        {
            // Rows of an older text must not be picked: Enter right after retyping would add, or remove, the wrong city.
            if (SearchBox.Text != _shownFor || _results.Children.Count == 0 || _results.Children[0] is not Button first) return;
            if (e.Key == Key.Enter) { first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); e.Handled = true; }
            else if (e.Key == Key.Down) { first.Focus(); e.Handled = true; }
        };
        Unloaded += (_, _) => { _debounce.Stop(); _search?.Cancel(); };
        Refresh();
    }

    /// <summary>Redraws the chosen and popular cities (after the list changed).</summary>
    internal void Refresh()
    {
        _lists.Children.Clear();
        var keys = _chosen();
        var chosen = keys.Select(WorldCities.Resolve).OfType<WorldCities.City>().ToList();
        _lists.Children.Add(Label(UiText.Get("WorldClockYours")));
        for (var i = 0; i < chosen.Count; i++) _lists.Children.Add(ChosenRow(chosen[i], i, chosen.Count));

        _lists.Children.Add(Label(UiText.Get("WorldClockPopular")));
        var grid = new WrapPanel { Margin = new Thickness(-2, 0, -2, 0) };
        foreach (var city in WorldCities.Popular.Where(city => !keys.Contains(city.Key)))
        {
            var content = new StackPanel();
            content.Children.Add(Trimmed(city.Name, 11.5, FontWeights.SemiBold));
            content.Children.Add(Ui.Text(Time(city), 10.5, brushKey: "TextSecondary"));
            var button = Tile(content, city.Name, () => Pick(city.Key));
            button.Width = 340 / 3.0 - 4;
            button.Height = 44;
            button.Margin = new Thickness(2);
            grid.Children.Add(button);
        }
        _lists.Children.Add(grid);
    }

    internal async Task SearchAsync(string typed)
    {
        _debounce.Stop();
        _search?.Cancel();
        var source = _search = new CancellationTokenSource();
        var (found, strong) = await Task.Run(() => WorldCities.Find(typed, 30));
        if (source.IsCancellationRequested) return;
        if (strong || typed.Trim().Length < 3)
        {
            Show(found, found.Count == 0 ? UiText.Get("WorldClockNoCity") : null);
            if (typed.Trim().Length >= 3) _results.Children.Add(OnlineRow(typed, found, source));
            return;
        }
        Show(found, UiText.Get("WorldClockOnline"));
        await OnlineAsync(typed, found, source, 400);   // the pause: only what was meant to be typed leaves the PC
    }

    private Button OnlineRow(string typed, IReadOnlyList<WorldCities.City> found, CancellationTokenSource source)
    {
        var text = Ui.Text(UiText.Get("WorldClockSearchOnline"), 11, brushKey: "TextSecondary");
        text.HorizontalAlignment = HorizontalAlignment.Center;
        var row = Tile(text, text.Text, () =>
        {
            Show(found, UiText.Get("WorldClockOnline"));
            _ = OnlineAsync(typed, found, source, 0);
        });
        row.Margin = new Thickness(0, 3, 0, 1);
        return row;
    }

    private async Task OnlineAsync(string typed, IReadOnlyList<WorldCities.City> found, CancellationTokenSource source, int pause)
    {
        try
        {
            await Task.Delay(pause, source.Token);
            var online = await Online(typed, UiText.Get("CultureName").Split('-')[0], source.Token);
            if (source.IsCancellationRequested) return;
            var all = online.Select(WorldCities.FromOnline).OfType<WorldCities.City>().Concat(found).DistinctBy(city => city.Key).ToArray();
            Show(all, all.Length == 0 ? UiText.Get("WorldClockNoCity") : null);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException)
        {
            if (!source.IsCancellationRequested) Show(found, UiText.Get("WorldClockOffline"));
        }
    }

    private void Show(IReadOnlyList<WorldCities.City> cities, string? status)
    {
        _results.Children.Clear();
        _shownFor = SearchBox.Text;
        foreach (var city in cities) _results.Children.Add(ResultRow(city));
        _status.Text = status ?? "";
        _status.Visibility = status is null ? Visibility.Collapsed : Visibility.Visible;
        // While answers are on screen they have the room to themselves.
        _lists.Visibility = SearchBox.Text.Trim().Length >= 2 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Pick(string key)
    {
        var keys = _max == 1 ? [key] : WorldCities.Toggle(_chosen(), key, _max);
        SearchBox.Clear();
        _save(keys);
        Refresh();
    }

    private Button ResultRow(WorldCities.City city)
    {
        var chosen = _chosen().Contains(city.Key);
        var row = Tile(Line(city, chosen ? FontWeights.Bold : FontWeights.SemiBold), WorldCities.Describe(city), () => Pick(city.Key));
        row.Margin = new Thickness(0, 1, 0, 1);
        if (chosen) row.SetResourceReference(Control.BorderBrushProperty, "WidgetAccent");
        return row;
    }

    private FrameworkElement ChosenRow(WorldCities.City city, int index, int count)
    {
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        if (_max > 1)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            buttons.Children.Add(Small("↑", "WorldClockUp", city, index > 0, () => Save(WorldCities.Move(_chosen(), city.Key, -1))));
            buttons.Children.Add(Small("↓", "WorldClockDown", city, index < count - 1, () => Save(WorldCities.Move(_chosen(), city.Key, 1))));
            buttons.Children.Add(Small("✕", "WorldClockRemove", city, count > 1, () => Save(WorldCities.Toggle(_chosen(), city.Key, _max))));
            DockPanel.SetDock(buttons, Dock.Right);
            row.Children.Add(buttons);
        }
        row.Children.Add(Line(city, FontWeights.SemiBold));
        return row;

        void Save(List<string> keys)
        {
            _save(keys);
            Refresh();
        }
    }

    // Name over "region, country" on the left, the time and the difference to here on the right.
    private static DockPanel Line(WorldCities.City city, FontWeight weight)
    {
        var line = new DockPanel();
        var clock = Ui.Text(Time(city), 10.5, brushKey: "TextSecondary");
        clock.VerticalAlignment = VerticalAlignment.Center;
        clock.Margin = new Thickness(6, 0, 4, 0);
        DockPanel.SetDock(clock, Dock.Right);
        line.Children.Add(clock);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Trimmed(city.Name, 11.5, weight));
        var where = Trimmed(WorldCities.Where(city), 10, FontWeights.Normal);
        where.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        text.Children.Add(where);
        line.Children.Add(text);
        return line;
    }

    private static string Time(WorldCities.City city) => WorldCities.TimeIn(city.Zone, DateTimeOffset.Now) is { } time
        ? $"{TimeFormat.Short(time)} · \u200E{WorldCities.Offset(city.Zone, DateTimeOffset.Now)}" : "–";   // the mark keeps "−3" from reading "3−" in Arabic

    private static TextBlock Trimmed(string text, double size, FontWeight weight)
    {
        var block = Ui.Text(text, size, weight);
        block.TextTrimming = TextTrimming.CharacterEllipsis;
        return block;
    }

    private static TextBlock Label(string text)
    {
        var label = Ui.Text(text, 11, FontWeights.SemiBold, "TextSecondary");
        label.Margin = new Thickness(0, 6, 0, 3);
        return label;
    }

    private static Button Tile(object content, string name, Action click)
    {
        var button = new Button { Content = content, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        button.SetResourceReference(StyleProperty, "WidgetTileButton");
        button.Height = double.NaN;
        button.MinHeight = 34;
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => click();
        return button;
    }

    private static Button Small(string glyph, string key, WorldCities.City city, bool enabled, Action click)
    {
        var button = new Button { Content = glyph, IsEnabled = enabled };
        button.SetResourceReference(StyleProperty, "WidgetIconButton");
        button.ToolTip = UiText.Format(key, city.Name);
        AutomationProperties.SetName(button, UiText.Format(key, city.Name));
        button.Click += (_, _) => click();
        return button;
    }
}
