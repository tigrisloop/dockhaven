using Dockhaven.Models;
using Dockhaven.Services.Notifications;
using Dockhaven.Services.Widgets;

namespace Dockhaven.Services;

internal enum AlertKind { Cpu, Memory, Gpu, Temperature }

/// <summary>
/// When an alert is due: its level held for a minute, then not again for a quarter of an hour. Quiet mode holds it back without
/// using it up. The clock is given, one that only goes forward.
/// </summary>
internal sealed class SystemAlertRules
{
    internal static readonly TimeSpan Hold = TimeSpan.FromMinutes(1), Pause = TimeSpan.FromMinutes(15), Gap = TimeSpan.FromSeconds(10);

    private readonly Dictionary<AlertKind, (TimeSpan? Since, TimeSpan? Told)> _state = [];
    private TimeSpan? _last;

    public IReadOnlyList<(AlertKind Kind, double Value)> Check(SystemReading reading, SystemMonitorSettings settings, TimeSpan now, bool quiet)
    {
        // Nothing is known about a time without readings (sleep, a locked session): the level was not "held" through it.
        var gap = _last is { } last && now - last > Gap;
        _last = now;
        List<(AlertKind, double)> due = [];
        foreach (var (kind, level, value) in new[]
        {
            (AlertKind.Cpu, settings.CpuAlert, reading.Cpu),
            (AlertKind.Memory, settings.MemoryAlert, reading.Ram),
            (AlertKind.Gpu, settings.GpuAlert, reading.Gpu),
            (AlertKind.Temperature, settings.TemperatureAlert, reading.Temperature)
        })
        {
            if (level <= 0) { _state.Remove(kind); continue; }
            var (since, told) = _state.GetValueOrDefault(kind);
            since = value >= level ? (gap ? now : since ?? now) : null; // a missing value is not above anything
            if (!quiet && now - since >= Hold && !(now - told < Pause))
            {
                due.Add((kind, value!.Value));
                told = now;
            }
            _state[kind] = (since, told);
        }
        return due;
    }
}

/// <summary>
/// The alerts at work. Like the low-battery watcher: without an alert set there is no watcher of the sampler, so no timer.
/// Under a full-screen app it rests (quiet mode would hold its alerts back anyway).
/// </summary>
internal sealed class SystemAlertWatcher : IDisposable
{
    private readonly ApplicationPreferences _preferences;
    private readonly SystemMetrics _metrics;
    private readonly Func<TimeSpan> _clock;
    private readonly Func<bool> _quiet, _fullScreen;
    private readonly Func<AlertKind, SystemReading, Task<string?>> _blame;
    private readonly Action<AlertKind, double, string?> _show;
    private SystemAlertRules _rules = new();
    private MetricsWatch? _watch;

    internal SystemAlertWatcher(ApplicationPreferences preferences, SystemMetrics metrics, Func<TimeSpan> clock, Func<bool> quiet, Func<bool> fullScreen,
        Func<AlertKind, SystemReading, Task<string?>> blame, Action<AlertKind, double, string?> show)
    {
        (_preferences, _metrics, _clock, _quiet, _fullScreen, _blame, _show) = (preferences, metrics, clock, quiet, fullScreen, blame, show);
        _preferences.Changed += Changed;
        Sync();
    }

    internal SystemAlertWatcher(ApplicationPreferences preferences)
        : this(preferences, SystemMetrics.Shared, () => TimeSpan.FromMilliseconds(Environment.TickCount64),
            () => QuietMode.IsQuiet(NotificationCenter.Settings(), DateTime.Now, FullScreen.AppInFront()), FullScreen.AppInFront,
            Blame, (kind, value, app) => Show(preferences, kind, value, app)) { }

    private SystemMonitorSettings Settings => _preferences.Current.SystemMonitor ?? new();

    private void Changed(object? sender, EventArgs e) => Sync();

    private void Sync()
    {
        var settings = Settings;
        if (settings is { CpuAlert: <= 0, MemoryAlert: <= 0, GpuAlert: <= 0, TemperatureAlert: <= 0 })
        {
            _watch?.Dispose();
            _watch = null;
            _rules = new();
            return;
        }
        _watch ??= _metrics.Watch(Take, _fullScreen);
        _watch.Parts = Parts(settings, null);
    }

    // For a temperature alone the graphics engines are read only while the card is hot: they only name who heats it.
    private static MetricParts Parts(SystemMonitorSettings settings, double? temperature) =>
        (settings.GpuAlert > 0 || settings.TemperatureAlert > 0 && temperature >= settings.TemperatureAlert ? MetricParts.Gpu : MetricParts.Basic)
        | (settings.TemperatureAlert > 0 ? MetricParts.Card : MetricParts.Basic);

    private async void Take(SystemReading reading)
    {
        if (_watch is null) return;
        var settings = Settings;
        _watch.Parts = Parts(settings, reading.Temperature);
        foreach (var (kind, value) in _rules.Check(reading, settings, _clock(), _quiet()))
        {
            try
            {
                var app = await _blame(kind, reading);
                if (_watch is not null) _show(kind, value, app); // switched off while the culprit was looked for
            }
            catch (Exception ex) { AppLog.Write("System alert failed: " + ex.GetType().Name); }
        }
    }

    /// <summary>The program to blame. The processes are looked at only now, never between alerts.</summary>
    private static Task<string?> Blame(AlertKind kind, SystemReading reading) => Task.Run(async () =>
    {
        var sampler = new CpuSampler();
        switch (kind)
        {
            case AlertKind.Cpu:
                sampler.Sample(1); // the baseline
                await Task.Delay(SystemMetrics.Every);
                return sampler.Sample(1).FirstOrDefault()?.Name;
            case AlertKind.Memory:
                return sampler.Largest()?.Name;
            default:
                return reading.GpuProcess > 0 ? sampler.NameOf(reading.GpuProcess) : null;
        }
    });

    internal static string Message(AlertKind kind, double value, string? app, bool fahrenheit)
    {
        var level = kind == AlertKind.Temperature ? RegionUnits.Degrees(value, fahrenheit) : UiText.Percent(value);
        return UiText.Format("SystemMonitorAlert" + kind, level, app ?? UiText.Get("SystemMonitorUnknownApp"));
    }

    private static void Show(ApplicationPreferences preferences, AlertKind kind, double value, string? app) =>
        Dockhaven.Widgets.Ui.ShowHud(kind switch { AlertKind.Memory => "IconMemory", AlertKind.Cpu => "IconCpu", _ => "IconActivity" },
            Message(kind, value, app, RegionUnits.IsFahrenheit(preferences.Current.WidgetOptions.TemperatureUnit)));

    public void Dispose()
    {
        _preferences.Changed -= Changed;
        _watch?.Dispose();
        _watch = null;
    }
}
