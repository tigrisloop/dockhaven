using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// Prayer times: the tile shows the next prayer and the time left; the card lists the day's times and lets you set
/// the city and the calculation method (Sunni: Muslim World League, Shia: Jafari). Times come from the Aladhan service.
/// </summary>
public sealed class PrayerWidget : DockWidget
{
    // Ja'fari (Shia) times only; see PrayerTimes.
    private static readonly string[] Names = ["Fajr", "Sunrise", "Dhuhr", "Asr", "Maghrib", "Isha", "Midnight"];

    private readonly Button _tile;
    private readonly WidgetPopup _popup;
    private readonly TextBlock _next;
    private readonly TextBlock _left;
    private readonly StackPanel _card = new() { FlowDirection = FlowDirection.RightToLeft, Language = System.Windows.Markup.XmlLanguage.GetLanguage("ar-IQ") };
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) };
    private WidgetSettings _settings = new();
    private PrayerSchedule.CachedSchedule? _schedule;
    private IDisposable? _subscription;
    private string? _key;
    private string? _zone;
    private bool _started;
    private bool _failed;
    private CancellationTokenSource? _load;

    public PrayerWidget()
    {
        var icon = Ui.Icon("IconMoon", 12);
        icon.Margin = new Thickness(0, 0, 6, 0);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _next = Ui.Text(UiText.ArabicText("PrayTitle"), 11.5, FontWeights.SemiBold);
        _left = Ui.Text("", 10, brushKey: "TextSecondary"); // not shown in the tile; its text is the tooltip
        text.Children.Add(_next);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon);
        row.Children.Add(text);
        _tile = Ui.Tile(row, (_, _) => Toggle(), 8);
        row.FlowDirection = FlowDirection.RightToLeft;
        row.Language = _card.Language;
        row.SetResourceReference(TextBlock.FontFamilyProperty, "ArabicFont");
        _card.SetResourceReference(TextBlock.FontFamilyProperty, "ArabicFont");
        _popup = new WidgetPopup(_tile);
        _popup.Closed += (_, _) => { _compass?.Stop(); _compass = null; };
        _timer.Tick += (_, _) => Tick();
    }

    public override string Id => WidgetIds.Prayer;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();

    public override void Start()
    {
        if (_started) return;
        _started = true;
        UiText.Current.PropertyChanged += LanguageChanged;
        PrayerSchedule.Refreshed += OnRefreshed;
        Tick();
        _timer.Start();
    }

    public override void Stop()
    {
        if (!_started) return;
        _started = false;
        _timer.Stop();
        UiText.Current.PropertyChanged -= LanguageChanged;
        PrayerSchedule.Refreshed -= OnRefreshed;
        ReleaseSchedule();
        _popup.Close();
    }

    public override void SetLive(bool live)
    {
        if (!_started) return;
        if (!live)
        {
            _timer.Stop();
            return;
        }
        Tick();
        _timer.Start();
    }

    public override void ApplySettings(WidgetSettings settings)
    {
        _settings = settings;
        Tick();
    }

    private static string Name(string key) => UiText.ArabicText("Pray" + key);

    private CityResult? Location => PrayerSchedule.LocationFor((Application.Current as App)?.Prefs.PrayerLocation, _settings.PrayerCity, _settings.PrayerCountry);

    private string CurrentKey(DateTime day) => PrayerSchedule.KeyFor(
        day, _settings.PrayerCity, _settings.PrayerCountry, PrayerSchedule.LocationKey(Location));

    private PrayerSchedule.CachedSchedule? ScheduleFor(DateTime day) =>
        _schedule is { } schedule && schedule.Matches(CurrentKey(day), TimeZoneInfo.Local.Id, day)
            ? schedule : null;

    private void LanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args) => Tick();

    private void ReleaseSchedule()
    {
        _load?.Cancel();
        _load = null;
        _subscription?.Dispose();
        _subscription = null;
        _key = null;
        _schedule = null;
    }

    private void OnRefreshed(string key)
    {
        if (_key == key && key == CurrentKey(DateTime.Today)) Tick();
    }

    private void Tick()
    {
        if (!_started) return;
        var day = DateTime.Today;
        var key = CurrentKey(day);
        var zone = TimeZoneInfo.Local.Id;
        if (_key != key || _zone != zone)
        {
            ReleaseSchedule();
            _key = key;
            _zone = zone;
            _failed = false;
            _subscription = PrayerSchedule.Watch(key, () => _started && key == CurrentKey(DateTime.Today), Tick);
            _ = LoadAsync(key, PrayerSchedule.CreateFetch(key, day, _settings.PrayerCity, _settings.PrayerCountry, Location));
        }
        _schedule = PrayerSchedule.TryGetCached(key);
        if (_schedule is not null) _failed = false;
        Render();
    }

    private async Task LoadAsync(string key, Func<CancellationToken, Task<Dictionary<string, TimeSpan>>> fetch)
    {
        using var load = new CancellationTokenSource();
        _load = load;
        try
        {
            await PrayerSchedule.GetAsync(key, fetch, load.Token);
        }
        catch (Exception ex) when (PrayerSchedule.IsFetchFailure(ex))
        {
            if (load.IsCancellationRequested || key != CurrentKey(DateTime.Today)) return;
            _failed = true;
            Render();
        }
        finally
        {
            if (_load == load) _load = null;
        }
    }

    /// <summary>The next of the five prayers (sunrise is shown in the card but is not a prayer) and when it starts.</summary>
    private (string Name, DateTime At)? Next()
    {
        var now = DateTime.Now;
        if (ScheduleFor(now.Date) is not { } schedule) return null;
        var skipped = Dockhaven.Services.PrayerReminder.Skipped(((App)Application.Current).FeaturePreferences.Current.PrayerSkip);
        var shown = PrayerReminder.Prayers.Where(name => !skipped.Contains(name)).ToArray();
        if (shown.Length == 0) return null;
        foreach (var name in shown)
        {
            var at = now.Date + schedule.Times[name];
            if (at > now) return (name, at);
        }
        // After the last prayer of the day: tomorrow's first (its own schedule when known, otherwise today's time) keeps the countdown alive.
        var next = ScheduleFor(now.Date.AddDays(1)) ?? schedule;
        return (shown[0], now.Date.AddDays(1) + next.Times[shown[0]]);
    }

    private static string Left(TimeSpan span) => Dockhaven.Services.TimeFormat.Digits(span.TotalHours >= 1
        ? UiText.ArabicFormat("PrayLeftHours", (int)span.TotalHours, span.Minutes)
        : UiText.ArabicFormat("PrayLeftMinutes", Math.Max(1, (int)Math.Ceiling(span.TotalMinutes))));

    private void Render()
    {
        if (Next() is { } next)
        {
            _next.Text = Name(next.Name) + "  " + Dockhaven.Services.TimeFormat.Short(next.At);
            _left.Text = Left(next.At - DateTime.Now);
        }
        else
        {
            _next.Text = UiText.ArabicText("PrayTitle");
            _left.Text = ScheduleFor(DateTime.Today) is not null ? _next.Text : UiText.ArabicText(_failed ? "PrayOffline" : "PrayLoading");
        }
        _tile.ToolTip = _left.Text;
        if (_popup.IsOpen) Build();
    }

    private void Build()
    {
        _compass?.Stop();
        _compass = null;
        _card.Children.Clear();
        var title = UiText.ArabicText("PrayTitle");
        var schedule = ScheduleFor(DateTime.Today);
        if (schedule is not null)
        {
            var saved = TimeFormat.Short(schedule.SavedUtc.LocalDateTime);
            title += " · " + UiText.Format("PrayerUpdated", "\u2066" + saved + "\u2069");
        }
        _card.Children.Add(Ui.Header(title, () => _popup.Close()));
        var next = Next();
        if (schedule is null)
        {
            var message = Ui.Text(UiText.ArabicText(_failed ? "PrayOffline" : "PrayLoading"), 11.5, brushKey: "TextSecondary");
            message.Margin = new Thickness(0, 0, 0, 8);
            _card.Children.Add(message);
        }
        else
        {
            foreach (var name in Names)
            {
                var current = next?.Name == name;
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var time = Ui.Text(TimeFormat.Short(schedule.Times[name]), 13, current ? FontWeights.Bold : FontWeights.SemiBold);
                time.FlowDirection = FlowDirection.LeftToRight;
                DockPanel.SetDock(time, Dock.Right);
                row.Children.Add(time);
                row.Children.Add(Ui.Text(Name(name), 13, current ? FontWeights.Bold : FontWeights.Normal, current ? "TextPrimary" : "TextSecondary"));
                if (current) row.Children[1].SetValue(TextBlock.ForegroundProperty, Ui.Solid("#FF30D158"));
                _card.Children.Add(row);
            }
        }

        AddCalendarLines();
        var location = Ui.Text("المدينة: " + (string.IsNullOrWhiteSpace(_settings.PrayerCountry) ? _settings.PrayerCity : _settings.PrayerCity + "، " + _settings.PrayerCountry) + "  \u2315", 11, brushKey: "TextSecondary");
        location.Margin = new Thickness(0, 10, 0, 0);
        location.Cursor = Cursors.Hand;
        location.ToolTip = "ابحث عن مدينة بالعربية أو الإنجليزية";
        location.MouseLeftButtonUp += (_, _) =>
        {
            if (Application.Current is not App app || CityPicker.Pick(app) is not { } picked) return;
            app.Change(() => { app.Prefs.PrayerCity = picked.Name; app.Prefs.PrayerCountry = picked.Country; app.Prefs.PrayerLocation = picked; });
            UpdateSettings(s => s with { PrayerCity = picked.Name, PrayerCountry = picked.Country });
        };
        _card.Children.Add(location);

        // The method is chosen from a list (the open list is part of this card, so the pop-up stays open).
        var methods = PrayerTimes.Methods;
        AddChoice("الطريقة", methods.Select(m => m.Arabic).ToArray(), Math.Max(0, Array.FindIndex(methods, m => m.Id == PrayerTimes.Method)),
            () => _methodList, open => _methodList = open,
            index => { if (Application.Current is App app) app.Change(() => app.Prefs.PrayerMethod = methods[index].Id); });
        if (!PrayerTimes.IsShia)
            AddChoice("العصر", ["الجمهور (الشافعي والمالكي والحنبلي)", "الحنفي"], PrayerTimes.Hanafi ? 1 : 0, () => _asrList, open => _asrList = open,
                index => { if (Application.Current is App app) app.Change(() => app.Prefs.PrayerHanafi = index == 1); });

        var source = Ui.Text(UiText.ArabicText("PraySource"), 10, brushKey: "TextSecondary");
        source.Margin = new Thickness(0, 8, 0, 0);
        _card.Children.Add(source);
    }

    /// <summary>The Hijri date, the next occasions, and the direction of the Qibla with an arrow that points the right way.</summary>
    private void AddCalendarLines()
    {
        var adjust = App.Current is App app ? app.Prefs.HijriAdjust : 0;
        var hijri = Hijri.Format(DateTime.Today, adjust, arabic: true);
        if (hijri.Length > 0)
        {
            var line = Ui.Text(hijri, 12.5, FontWeights.SemiBold);
            line.Margin = new Thickness(0, 10, 0, 0);
            _card.Children.Add(line);
            foreach (var extra in new[] { Hijri.NextOccasion(DateTime.Today, adjust, true), Hijri.Countdown(DateTime.Today, adjust, true) })
            {
                if (extra.Length == 0) continue;
                var text = Ui.Text(extra, 11, brushKey: "TextSecondary");
                text.Margin = new Thickness(0, 2, 0, 0);
                _card.Children.Add(text);
            }
        }
        if (App.Current is App ramadanApp && RamadanHost.Shared.Current(ramadanApp, DateTime.Now) is { } ramadan)
        {
            var line = Ui.Text(RamadanHost.Line(ramadan), 12.5, FontWeights.SemiBold);
            line.Margin = new Thickness(0, 8, 0, 0);
            _card.Children.Add(line);
            if (ramadanApp.Prefs.RamadanDua.Length > 0)
            {
                var dua = Ui.Text(ramadanApp.Prefs.RamadanDua, 11.5, brushKey: "TextSecondary");
                dua.TextWrapping = TextWrapping.Wrap;
                dua.Margin = new Thickness(0, 2, 0, 0);
                _card.Children.Add(dua);
            }
        }
        var place = ScheduleFor(DateTime.Today)?.Place;
        if (place is null && Location is { } selected
            && PrayerSchedule.MatchesPlace(selected, _settings.PrayerCity.Trim(), _settings.PrayerCountry.Trim()))
            place = selected;
        if (place is not null)
        {
            var bearing = Qibla.Bearing(place.Latitude, place.Longitude);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            _compass = new QiblaCompass(bearing);
            _compass.Start();
            row.Children.Add(_compass);
            var caption = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
            caption.Children.Add(Ui.Text(Qibla.Describe(bearing, arabic: true), 12));
            var compass = _compass;
            var status = Ui.Text("", 10, brushKey: "TextSecondary");
            void RefreshHeading() => status.Text = compass.HasHeading ? "البوصلة تعمل" : "الشمال إلى الأعلى";
            compass.HeadingStatusChanged += RefreshHeading;
            RefreshHeading();
            caption.Children.Add(status);
            row.Children.Add(caption);
            _card.Children.Add(row);
        }
    }

    private bool _methodList, _asrList;
    private QiblaCompass? _compass;

    private void AddChoice(string caption, string[] options, int selected, Func<bool> isOpen, Action<bool> setOpen, Action<int> choose)
    {
        var header = Ui.Text(caption + ": " + options[selected] + (isOpen() ? "  \u25B4" : "  \u25BE"), 11, brushKey: "TextSecondary");
        header.Margin = new Thickness(0, 8, 0, 0);
        header.Cursor = Cursors.Hand;
        header.TextWrapping = TextWrapping.Wrap;
        header.MouseLeftButtonUp += (_, _) => { setOpen(!isOpen()); Build(); };
        _card.Children.Add(header);
        if (!isOpen()) return;
        for (var i = 0; i < options.Length; i++)
        {
            var index = i;
            var row = Ui.Text((i == selected ? "\u2713  " : "    ") + options[i], 11.5, i == selected ? FontWeights.SemiBold : FontWeights.Normal, i == selected ? "TextPrimary" : "TextSecondary");
            row.Margin = new Thickness(8, 4, 0, 0);
            row.Cursor = Cursors.Hand;
            row.TextWrapping = TextWrapping.Wrap;
            row.MouseLeftButtonUp += (_, _) => { setOpen(false); choose(index); Tick(); };
            _card.Children.Add(row);
        }
    }

    private void Toggle()
    {
        if (!_popup.IsOpen)
        {
            Tick();
            Build();
            _popup.SetContent(_card, 300);
        }
        _popup.Toggle();
    }
}
