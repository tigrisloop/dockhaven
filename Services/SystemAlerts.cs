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
    private readonly Action<IReadOnlyList<(AlertKind Kind, double Value, string? App)>> _show;
    private SystemAlertRules _rules = new();
    private MetricsWatch? _watch;

    internal SystemAlertWatcher(ApplicationPreferences preferences, SystemMetrics metrics, Func<TimeSpan> clock, Func<bool> quiet, Func<bool> fullScreen,
        Func<AlertKind, SystemReading, Task<string?>> blame, Action<IReadOnlyList<(AlertKind Kind, double Value, string? App)>> show)
    {
        (_preferences, _metrics, _clock, _quiet, _fullScreen, _blame, _show) = (preferences, metrics, clock, quiet, fullScreen, blame, show);
        _preferences.Changed += Changed;
        Sync();
    }

    internal SystemAlertWatcher(ApplicationPreferences preferences)
        : this(preferences, SystemMetrics.Shared, () => TimeSpan.FromMilliseconds(Environment.TickCount64),
            () => QuietMode.IsQuiet(NotificationCenter.Settings(), DateTime.Now, FullScreen.AppInFront()), FullScreen.AppInFront,
            Blame, due => Show(preferences, due)) { }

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
        var due = _rules.Check(reading, settings, _clock(), _quiet());
        if (due.Count == 0) return;
        var named = new List<(AlertKind, double, string?)>(); // one message: a second one would replace the first
        foreach (var (kind, value) in due)
        {
            string? app = null;
            try { app = await _blame(kind, reading); }
            catch (Exception ex) { AppLog.Write("System alert: no app named: " + ex.GetType().Name); }
            named.Add((kind, value, app));
        }
        try { if (_watch is not null) _show(named); } // switched off while the culprits were looked for
        catch (Exception ex) { AppLog.Write("System alert failed: " + ex.GetType().Name); }
    }

    /// <summary>The program to blame. The processes are looked at only now, never between alerts.</summary>
    internal static Task<string?> Blame(AlertKind kind, SystemReading reading) => Task.Run(async () =>
    {
        var sampler = new CpuSampler();
        switch (kind)
        {
            case AlertKind.Cpu:
                sampler.Sample(int.MaxValue); // the baseline
                await Task.Delay(SystemMetrics.Every);
                return CpuCulprit(reading.Cpu ?? 0, sampler.Sample(int.MaxValue));
            case AlertKind.Memory:
                return sampler.Largest()?.Name;
            case AlertKind.Temperature when reading.SeveralChips:
                return null; // the engines do not say which chip is the hot NVIDIA card
            default:
                return reading.GpuProcess > 0 ? sampler.NameOf(reading.GpuProcess) : null;
        }
    });

    /// <summary>
    /// The busiest program, or nobody when the load that no readable program accounts for is larger than its own: protected
    /// processes (an antivirus scan, Windows itself) cannot be read, and a bystander must not be blamed for them.
    /// </summary>
    internal static string? CpuCulprit(double load, IReadOnlyList<CpuUser> busiest) =>
        busiest.Count > 0 && load - busiest.Sum(user => user.Percent) <= busiest[0].Percent ? busiest[0].Name : null;

    internal static string Joined(IReadOnlyList<(AlertKind Kind, double Value, string? App)> due, bool fahrenheit) =>
        string.Join("\n", due.Select(alert => Message(alert.Kind, alert.Value, alert.App, fahrenheit)));

    internal static string Message(AlertKind kind, double value, string? app, bool fahrenheit)
    {
        var level = kind == AlertKind.Temperature ? RegionUnits.Degrees(value, fahrenheit) : UiText.Percent(value);
        return UiText.Format("SystemMonitorAlert" + kind, level, app ?? UiText.Get("SystemMonitorUnknownApp"));
    }

    private static void Show(ApplicationPreferences preferences, IReadOnlyList<(AlertKind Kind, double Value, string? App)> due) =>
        Dockhaven.Widgets.Ui.ShowHud(due[0].Kind switch { AlertKind.Memory => "IconMemory", AlertKind.Cpu => "IconCpu", _ => "IconActivity" },
            Joined(due, RegionUnits.IsFahrenheit(preferences.Current.WidgetOptions.TemperatureUnit)));

    public void Dispose()
    {
        _preferences.Changed -= Changed;
        _watch?.Dispose();
        _watch = null;
    }
}
