using System.Windows;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>Morning or evening azkar (Quran verses read at those times) and a verse of the moment. Works offline. Text is shown as bundled, never changed.</summary>
public sealed class AzkarWidget : DockWidget
{
    private readonly Button _tile;
    private readonly WidgetPopup _popup;
    private bool _showAzkar = true;
    private int _index;
    private IDisposable? _watch;

    public AzkarWidget()
    {
        _tile = Ui.Tile(Ui.Text("﷽", 15, FontWeights.SemiBold), (_, _) => Toggle(), 12);
        _tile.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding("[Widget_azkar]") { Source = UiText.Current });
        _tile.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty, new System.Windows.Data.Binding("[Widget_azkar]") { Source = UiText.Current });
        _popup = new WidgetPopup(_tile);
    }

    public override string Id => WidgetIds.Azkar;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();
    public override void Stop() { _popup.Close(); _watch?.Dispose(); _watch = null; }

    public override void ApplySettings(WidgetSettings settings)
    {
        // Keeps the day's prayer times fetched (the same cache the prayer widget uses); without them the fixed fallback times are used.
        _watch?.Dispose();
        var city = PrayerSchedule.LocationFor((Application.Current as App)?.Prefs.PrayerLocation, settings.PrayerCity, settings.PrayerCountry);
        var key = PrayerSchedule.KeyFor(DateTime.Today, settings.PrayerCity, settings.PrayerCountry, PrayerSchedule.LocationKey(city));
        _watch = PrayerSchedule.Watch(key, () => true, () => { });
    }

    private (TimeSpan? Fajr, TimeSpan? Asr) PrayerTimesToday()
    {
        var settings = Current;
        var city = PrayerSchedule.LocationFor((Application.Current as App)?.Prefs.PrayerLocation, settings.PrayerCity, settings.PrayerCountry);
        var key = PrayerSchedule.KeyFor(DateTime.Today, settings.PrayerCity, settings.PrayerCountry, PrayerSchedule.LocationKey(city));
        if (PrayerSchedule.TryGetCached(key) is not { } cache) return (null, null);
        return (cache.Times.TryGetValue("Fajr", out var fajr) ? fajr : null, cache.Times.TryGetValue("Asr", out var asr) ? asr : null);
    }

    private void Toggle()
    {
        if (!_popup.IsOpen)
        {
            var (fajr, asr) = PrayerTimesToday();
            _showAzkar = true;
            _index = 0;
            Build(AzkarSet.For(DateTime.Now.TimeOfDay, fajr, asr));
        }
        _popup.Toggle();
    }

    private void Build(AzkarPeriod period)
    {
        var entries = _showAzkar ? AzkarSet.ForPeriod(period, PrayerTimes.IsShia) : AzkarSet.Entries(false);
        _index = Math.Clamp(_index, 0, entries.Count - 1);
        var entry = entries[_index];
        var title = _showAzkar ? UiText.Get(period == AzkarPeriod.Morning ? "AzkarMorning" : "AzkarEvening") : UiText.Get("AzkarVerse");
        var root = new StackPanel();
        var next = Ui.IconButton(Ui.Icon("IconRefresh", 13), (_, _) => { _index = AzkarSet.Next(_index, entries.Count); Build(period); }, UiText.Get("AzkarNext"));
        var copy = Ui.IconButton(Ui.Icon("IconCopy", 13), (_, _) => CopyText(entry), UiText.Get("AzkarCopy"));
        root.Children.Add(Ui.Header(title, () => _popup.Close(), next, copy));
        var text = Ui.Text(entry.Text, 18);
        text.TextWrapping = TextWrapping.Wrap;
        text.FlowDirection = FlowDirection.RightToLeft;
        text.FontFamily = DockWindow.Arabic;
        text.Margin = new Thickness(4, 8, 4, 6);
        text.MaxWidth = 340;
        System.Windows.Automation.AutomationProperties.SetName(text, entry.Title + ": " + entry.Text);
        var body = new StackPanel();
        body.Children.Add(text);
        var meta = entry.Count > 1 ? UiText.Format("AzkarCount", entry.Count) + "  ·  " : "";
        body.Children.Add(Ui.Text(meta + entry.Title + "  ·  " + UiText.Get(entry.Sect == 1 ? "AzkarSourceHisn" : "AzkarSource"), 11, brushKey: "TextSecondary"));
        if (entry.Source.Length > 0)
        {
            var source = Ui.Text(entry.Source, 10.5, brushKey: "TextSecondary");
            source.TextWrapping = TextWrapping.Wrap;
            source.FlowDirection = FlowDirection.RightToLeft;
            source.FontFamily = DockWindow.Arabic;
            source.Margin = new Thickness(0, 4, 0, 0);
            body.Children.Add(source);
        }
        root.Children.Add(new ScrollViewer { Content = body, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var switcher = new Button { Content = UiText.Get(_showAzkar ? "AzkarShowVerse" : "AzkarShowAzkar"), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        switcher.SetResourceReference(FrameworkElement.StyleProperty, "SettingsButton");
        System.Windows.Automation.AutomationProperties.SetName(switcher, UiText.Get(_showAzkar ? "AzkarShowVerse" : "AzkarShowAzkar"));
        switcher.Click += (_, _) => { _showAzkar = !_showAzkar; _index = 0; Build(period); };
        root.Children.Add(switcher);
        _popup.SetContent(root, 360);
    }

    private static void CopyText(AzkarTexts.Entry entry)
    {
        try { Clipboard.SetText(entry.Text); }
        catch (System.Runtime.InteropServices.COMException ex) { AppLog.Write("Azkar copy: " + ex.Message); }
    }
}
