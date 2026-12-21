using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// Currency converter: the tile shows one unit of the first currency in the second (1 USD = 34,21 ₺); the card
/// converts any amount between any two of the bank's currencies. Rates are the European Central Bank's daily reference
/// rates (frankfurter.app, no key, no personal data sent), fetched at most every six hours and only while the widget is
/// shown; the last ones are kept on disk and shown, with their time, when there is no network. A currency the bank does
/// not publish (IQD…) can be given the person's own rate, marked "your rate".
/// </summary>
public sealed class CurrencyWidget : DockWidget
{
    private static readonly string[] Common = ["TRY", "USD", "EUR", "GBP", "CHF", "JPY"];
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly TimeSpan Fresh = TimeSpan.FromHours(6);

    private readonly Button _tile;
    private readonly WidgetPopup _popup;
    private readonly TextBlock _pair;
    private readonly TextBlock _rate;
    private readonly TextBox _amount = new() { Text = "100" };
    private readonly TextBlock _result = Ui.Text("", 26, FontWeights.Bold);
    private readonly TextBlock _status = Ui.Text("", 10.5, brushKey: "TextSecondary");
    // Rebuilt with the card: a button still sitting in the previous card's panel cannot be added to the new one.
    private Button? _fromButton;
    private Button? _toButton;
    private readonly System.Windows.Threading.DispatcherTimer _refresh = new() { Interval = TimeSpan.FromHours(1) };
    // Rates against the euro (the bank's base): 1 EUR = rate[code].
    private Dictionary<string, double> _rates = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _fetchedAt;      // UTC, of the rates in memory (from the network or the disk)
    private DateTime _checkedAt;      // UTC, of the last network try that worked
    private string? _rateDate;
    private bool _loading, _offline, _started;
    private int _picking;             // 0 none, 1 choosing the first currency, 2 the second
    private bool _ownRate;
    private StackPanel? _card;

    public CurrencyWidget()
    {
        var icon = Ui.Icon("IconSwap", 14);
        icon.Margin = new Thickness(0, 0, 8, 0);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _pair = Ui.Text("", 10, brushKey: "TextSecondary");
        _rate = Ui.Text("…", 13.5, FontWeights.Bold);
        _rate.FontFeatures();
        text.Children.Add(_pair);
        text.Children.Add(_rate);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon);
        row.Children.Add(text);
        _tile = Ui.Tile(row, (_, _) => Toggle());
        _popup = new WidgetPopup(_tile);

        _amount.SetResourceReference(FrameworkElement.StyleProperty, "WidgetTextBox");
        _amount.FontSize = 18;
        _amount.TextChanged += (_, _) => RenderCard();
        _amount.KeyDown += (_, e) => { if (e.Key == Key.Escape) _popup.Close(); };
        _result.FontFeatures();
        _result.Margin = new Thickness(2, 10, 0, 2);
        _refresh.Tick += (_, _) => _ = LoadAsync();
        UiText.Current.PropertyChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // The language object is shared by every thread; only the thread that owns this widget may touch it.
        if (_tile.Dispatcher.CheckAccess()) Render();
    }

    public override void Dispose()
    {
        UiText.Current.PropertyChanged -= OnLanguageChanged; // the language object outlives every widget
        base.Dispose();
    }

    public override string Id => WidgetIds.Currency;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();

    public override void Start()
    {
        _started = true;
        // The last rates first, so the tile has a number before (and without) the network.
        if (_rates.Count == 0 && CurrencyRates.Load() is { } saved)
        {
            _rates = new Dictionary<string, double>(saved.Rates, StringComparer.OrdinalIgnoreCase);
            _rateDate = saved.Date;
            _fetchedAt = saved.FetchedUtc;
            Render();
        }
        _refresh.Start();
        _ = LoadAsync();
    }

    public override void Stop()
    {
        _started = false;
        _refresh.Stop();
        _popup.Close();
    }

    public override void ApplySettings(WidgetSettings settings) => Render();

    private Dictionary<string, double> Custom => CurrencyRates.ParseCustom(Current.CurrencyCustom);

    private async Task LoadAsync()
    {
        if (_loading || !_started || (DateTime.UtcNow - _checkedAt < Fresh && _rates.Count > 0)) return;
        _loading = true;
        try
        {
            using var stream = await Http.GetStreamAsync("https://api.frankfurter.app/latest?from=EUR");
            using var json = await JsonDocument.ParseAsync(stream);
            var rates = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["EUR"] = 1 };
            foreach (var rate in json.RootElement.GetProperty("rates").EnumerateObject()) rates[rate.Name] = rate.Value.GetDouble();
            _rates = rates;
            _rateDate = json.RootElement.TryGetProperty("date", out var date) ? date.GetString() : null;
            _fetchedAt = _checkedAt = DateTime.UtcNow;
            _offline = false;
            CurrencyRates.Save(new CurrencyRates.Saved(_fetchedAt, _rateDate, rates));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            AppLog.Write("Döviz kurları alınamadı: " + ex.Message);
            _offline = true;
        }
        finally
        {
            _loading = false;
        }
        Render();
    }

    /// <summary>How many <paramref name="to"/> one <paramref name="from"/> is worth; null until the rates are in.</summary>
    private double? Rate(string from, string to) => CurrencyRates.Rate(_rates, Custom, from, to);

    /// <summary>The currencies to choose from: the usual six, the rest of the bank's list, then the person's own.</summary>
    private IEnumerable<string> Codes() =>
        Common.Concat(_rates.Keys.Concat(Custom.Keys).Select(c => c.ToUpperInvariant()).Where(c => !Common.Contains(c)).Distinct().Order(StringComparer.Ordinal));

    private static string Symbol(string code) => code switch
    {
        "TRY" => "₺", "USD" => "$", "EUR" => "€", "GBP" => "£", "JPY" => "¥", _ => code
    };

    private static string Money(double value, string code) =>
        value.ToString(value >= 1000 ? "N0" : value >= 10 ? "N2" : "N4", CultureInfo.CurrentCulture) + " " + Symbol(code);

    private string Updated() => _fetchedAt == default ? "" : _fetchedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    private void Render()
    {
        var from = Current.CurrencyFrom;
        var to = Current.CurrencyTo;
        _pair.Text = $"1 {from}";
        _rate.Text = Rate(from, to) is { } rate ? Money(rate, to) : _loading || _fetchedAt == default ? "…" : "—";
        var own = Custom;
        _tile.ToolTip = UiText.Get("CurrencyTileHint")
            + (own.ContainsKey(from) || own.ContainsKey(to) ? " · " + UiText.Get("CurrencyYourRate") : "")
            + (_offline && _fetchedAt != default ? " · " + UiText.Format("CurrencyOfflineLast", _rateDate ?? "", Updated()) : "");
        if (_popup.IsOpen) RenderCard();
    }

    private void RenderCard()
    {
        var from = Current.CurrencyFrom;
        var to = Current.CurrencyTo;
        var own = Custom;
        if (_fromButton?.Content is TextBlock fromText) fromText.Text = from + (own.ContainsKey(from) ? " · " + UiText.Get("CurrencyYourRate") : "");
        if (_toButton?.Content is TextBlock toText) toText.Text = to + (own.ContainsKey(to) ? " · " + UiText.Get("CurrencyYourRate") : "");
        var text = _amount.Text.Trim().Replace(" ", "");
        var parsed = double.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount)
            || double.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out amount);
        _result.Text = !parsed ? "—" : Rate(from, to) is { } rate ? Money(amount * rate, to) : "…";
        _status.Text = _rates.Count == 0
            ? UiText.Get(_loading ? "CurrencyLoading" : "CurrencyOffline")
            : _offline ? UiText.Format("CurrencyOfflineLast", _rateDate ?? "", Updated())
            : UiText.Format("CurrencyUpdated", _rateDate ?? "", Updated());
    }

    private void Pick(int which)
    {
        _picking = _picking == which ? 0 : which;
        _ownRate = false;
        Rebuild();
    }

    private void Choose(string code)
    {
        var first = _picking == 1;
        var other = first ? Current.CurrencyTo : Current.CurrencyFrom;
        // Choosing the other side's currency swaps them, so the pair never has the same currency twice.
        UpdateSettings(s => first
            ? s with { CurrencyFrom = code, CurrencyTo = code == other ? s.CurrencyFrom : s.CurrencyTo }
            : s with { CurrencyTo = code, CurrencyFrom = code == other ? s.CurrencyTo : s.CurrencyFrom });
        _picking = 0;
        Rebuild();
    }

    private void Rebuild()
    {
        if (_card is null) return;
        Refill(_card);
        RenderCard();
    }

    /// <summary>Empties the card and fills it again. Every element that sits below the card's own children is made new.</summary>
    private void Refill(StackPanel card)
    {
        card.Children.Clear();
        FillCard(card);
    }

    private void FillCard(StackPanel root)
    {
        root.Children.Add(Ui.Header(UiText.Get("CurrencyTitle"), () => _popup.Close()));
        root.Children.Add(_amount);
        var pairs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        _fromButton = Ui.Pill("", (_, _) => Pick(1));
        _toButton = Ui.Pill("", (_, _) => Pick(2));
        pairs.Children.Add(_fromButton);
        var swap = Ui.IconButton(Ui.Icon("IconSwap", 13), (_, _) =>
            UpdateSettings(s => s with { CurrencyFrom = s.CurrencyTo, CurrencyTo = s.CurrencyFrom }), UiText.Get("CurrencySwap"), 34, 28);
        swap.Margin = new Thickness(4, 0, 4, 0);
        pairs.Children.Add(swap);
        pairs.Children.Add(_toButton);
        root.Children.Add(pairs);
        if (_picking != 0)
        {
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 5, Margin = new Thickness(-2, 8, -2, 0) };
            var chosen = _picking == 1 ? Current.CurrencyFrom : Current.CurrencyTo;
            foreach (var code in Codes())
            {
                var button = Ui.Pill(code, (_, _) => Choose(code));
                button.Margin = new Thickness(2);
                if (code == chosen) button.SetResourceReference(Control.BackgroundProperty, "WidgetAccent");
                grid.Children.Add(button);
            }
            root.Children.Add(new ScrollViewer { Content = grid, MaxHeight = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        }
        root.Children.Add(_result);
        var hint = Ui.Text(UiText.Get("CurrencyPickHint"), 10.5, brushKey: "TextSecondary");
        hint.TextWrapping = TextWrapping.Wrap;
        root.Children.Add(hint);
        _status.Margin = new Thickness(0, 4, 0, 0);
        _status.TextWrapping = TextWrapping.Wrap;
        root.Children.Add(_status);
        AddOwnRate(root);
    }

    /// <summary>"Set your own rate": 1 USD = n CODE, for a currency the bank does not publish. Opens for the currency of the pair that has no bank rate.</summary>
    private void AddOwnRate(StackPanel root)
    {
        var own = Custom;
        var missing = new[] { Current.CurrencyFrom, Current.CurrencyTo }.FirstOrDefault(c => !_rates.ContainsKey(c) || own.ContainsKey(c));
        if (!_ownRate)
        {
            var open = Ui.Pill(UiText.Get("CurrencySetRate"), (_, _) =>
            {
                _ownRate = true;
                Rebuild();
            });
            open.Margin = new Thickness(0, 8, 0, 0);
            open.HorizontalAlignment = HorizontalAlignment.Left;
            open.ToolTip = UiText.Get("CurrencyRateHelp");
            root.Children.Add(open);
            return;
        }
        var help = Ui.Text(UiText.Get("CurrencyRateHelp"), 10.5, brushKey: "TextSecondary");
        help.TextWrapping = TextWrapping.Wrap;
        help.Margin = new Thickness(0, 10, 0, 4);
        root.Children.Add(help);
        var code = new TextBox { Text = missing ?? "IQD", MaxLength = 3, Width = 60, ToolTip = UiText.Get("CurrencyRateCode"), CharacterCasing = CharacterCasing.Upper };
        var rate = new TextBox { Width = 90, Text = own.TryGetValue(code.Text, out var existing) ? existing.ToString("R", CultureInfo.CurrentCulture) : "" };
        code.SetResourceReference(FrameworkElement.StyleProperty, "WidgetTextBox");
        rate.SetResourceReference(FrameworkElement.StyleProperty, "WidgetTextBox");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var label = Ui.Text(UiText.Get("CurrencyRatePerDollar"), 12, FontWeights.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(0, 0, 6, 0);
        row.Children.Add(label);
        row.Children.Add(rate);
        var space = new FrameworkElement { Width = 6 };
        row.Children.Add(space);
        row.Children.Add(code);
        root.Children.Add(row);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var save = Ui.Pill(UiText.Get("CurrencyRateSave"), (_, _) =>
        {
            var ok = (double.TryParse(rate.Text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
                || double.TryParse(rate.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) && value > 0 && double.IsFinite(value) && CurrencyRates.CanBeOwn(code.Text);
            if (!ok)
            {
                Ui.ShowHud("IconSwap", UiText.Get("CurrencyRateBad"));
                return;
            }
            var table = Custom;
            table[code.Text.ToUpperInvariant()] = value;
            UpdateSettings(s => s with { CurrencyCustom = CurrencyRates.FormatCustom(table) });
            _ownRate = false;
            Rebuild();
        });
        save.Margin = new Thickness(0, 0, 6, 0);
        buttons.Children.Add(save);
        if (own.Count > 0)
            buttons.Children.Add(Ui.Pill(UiText.Get("CurrencyRateRemove"), (_, _) =>
            {
                var table = Custom;
                table.Remove(code.Text.ToUpperInvariant());
                UpdateSettings(s => s with { CurrencyCustom = table.Count == 0 ? null : CurrencyRates.FormatCustom(table) });
                _ownRate = false;
                Rebuild();
            }));
        root.Children.Add(buttons);
    }

    private void Toggle()
    {
        if (_popup.IsOpen)
        {
            _popup.Close();
            return;
        }
        _picking = 0;
        _ownRate = false;
        _card ??= new StackPanel();
        Refill(_card);
        _popup.SetContent(_card, 300);
        _popup.Toggle();
        RenderCard();
        _popup.FocusInput(_amount);
        _ = LoadAsync();
    }
}
