using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Services;
using Dockhaven.DesktopWidgets;
using Dockhaven.Services.Widgets;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>
/// The strip above the Quick Search results: weather, now playing (with play/pause) and the next prayer with a countdown.
/// It only reuses what is already running (the weather refresher, the media hub, the prayer cache) and starts no work of its own
/// beyond one 20-second timer while Quick Search is open. Off by default (Settings).
/// </summary>
internal sealed class QuickSearchStrip : Border, IDisposable
{
    private readonly TextBlock _weather = Ui.Text("", 12, brushKey: "TextSecondary");
    private readonly TextBlock _track = Ui.Text("", 12, brushKey: "TextSecondary");
    private readonly TextBlock _prayer = Ui.Text("", 12, brushKey: "TextSecondary");
    private readonly Button _play;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) };
    private IDisposable? _watch;
    private bool _disposed;

    public QuickSearchStrip()
    {
        Padding = new Thickness(18, 0, 18, 8);
        _track.TextTrimming = TextTrimming.CharacterEllipsis;
        _track.MaxWidth = 250;
        _play = Ui.IconButton(Ui.Icon("IconMusic", 12), (_, _) => MediaHub.Instance.Command(s => s.TryTogglePlayPauseAsync()), UiText.Get("MediaPlayPause"), 24, 22);
        System.Windows.Automation.AutomationProperties.SetName(_play, UiText.Get("MediaPlayPause"));
        var row = new DockPanel { LastChildFill = false };
        var media = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 0, 18, 0) };
        media.Children.Add(_track);
        media.Children.Add(_play);
        DockPanel.SetDock(_weather, Dock.Left);
        DockPanel.SetDock(_prayer, Dock.Right);
        DockPanel.SetDock(media, Dock.Left);
        row.Children.Add(_weather);
        row.Children.Add(media);
        row.Children.Add(_prayer);
        Child = row;
        System.Windows.Automation.AutomationProperties.SetName(this, UiText.Get("QuickStrip"));
        MediaHub.Instance.Subscribe(OnMedia);
        WeatherRefresh.Shared.Updated += OnWeather;
        WeatherRefresh.Shared.SetCity(Options.WeatherCity);
        WeatherRefresh.Shared.Start();
        _timer.Tick += (_, _) => ShowPrayer();
        _timer.Start();
        var key = PrayerKey();
        _watch = PrayerSchedule.Watch(key, () => !_disposed, () => Dispatcher.BeginInvoke(ShowPrayer));
        OnMedia();
        OnWeather();
        ShowPrayer();
    }

    private static Models.WidgetSettings Options => ((App)Application.Current).FeaturePreferences.Current.WidgetOptions;

    private static string PrayerKey()
    {
        var o = Options;
        var city = PrayerSchedule.LocationFor(((App)Application.Current).Prefs.PrayerLocation, o.PrayerCity, o.PrayerCountry);
        return PrayerSchedule.KeyFor(DateTime.Today, o.PrayerCity, o.PrayerCountry, PrayerSchedule.LocationKey(city));
    }

    private void OnWeather()
    {
        if (_disposed) return;
        Dispatcher.BeginInvoke(() =>
        {
            var report = WeatherRefresh.Shared.Report;
            _weather.Text = report is null ? "" : $"{report.City}  {RegionUnits.Degrees(report.Temperature, RegionUnits.IsFahrenheit(Options.TemperatureUnit))}  {WeatherService.Describe(report.Code)}";
        });
    }

    private void OnMedia()
    {
        if (_disposed) return;
        Dispatcher.BeginInvoke(() =>
        {
            var hub = MediaHub.Instance;
            var has = hub.HasMedia;
            _track.Text = has ? (hub.Artist.Length > 0 ? hub.Artist + " - " : "") + hub.Title : "";
            _play.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        });
    }

    private void ShowPrayer()
    {
        if (_disposed) return;
        if (PrayerSchedule.TryGetCached(PrayerKey()) is not { } cache) { _prayer.Text = ""; return; }
        _prayer.Text = NextPrayer.Find(DateTime.Now, cache.Times) is { } next
            ? UiText.ArabicText("Pray" + next.Name) + "  " + NextPrayer.Countdown(next.Remaining) : "";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _watch?.Dispose();
        MediaHub.Instance.Unsubscribe(OnMedia);
        WeatherRefresh.Shared.Updated -= OnWeather;
        WeatherRefresh.Shared.Stop();
    }
}
