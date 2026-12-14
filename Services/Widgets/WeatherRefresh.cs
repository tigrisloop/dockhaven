using System.Globalization;
using System.Net.NetworkInformation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Dockhaven.Services.Widgets;

/// <summary>Refresh scheduling for one active weather surface, retaining the most recent report for its current city.</summary>
internal sealed class WeatherRefresh
{
    private static readonly TimeSpan NormalInterval = TimeSpan.FromMinutes(15);
    private static WeatherRefresh? _shared;
    internal static WeatherRefresh Shared => _shared ??= new WeatherRefresh();
    private readonly WeatherService _service;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _timer;
    private CancellationTokenSource? _load;
    private int _listeners;
    private bool Active => _listeners > 0;
    private int _failures;
    private DateTimeOffset? _rateLimitUntil;
    private string _city = "";

    internal WeatherReport? Report { get; private set; }
    internal string? ErrorKey { get; private set; }
    internal bool Stale => Report is not null && ErrorKey is not null;
    internal event Action? Updated;

    internal WeatherRefresh(WeatherService? service = null)
    {
        _service = service ?? new WeatherService();
        _timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
        _timer.Tick += async (_, _) => { _timer.Stop(); await RefreshAsync(); };
    }

    internal void SetCity(string city)
    {
        var next = string.IsNullOrWhiteSpace(city) ? "İstanbul" : city.Trim();
        if (string.Equals(next, _city, StringComparison.OrdinalIgnoreCase)) return;
        _city = next;
        CancelLoad();
        Report = null;
        ErrorKey = null;
        _rateLimitUntil = null;
        _failures = 0;
        Updated?.Invoke();
        if (Active) _ = RefreshAsync();
    }

    internal void Start()
    {
        if (++_listeners != 1) return;
        NetworkChange.NetworkAvailabilityChanged += NetworkChanged;
        SystemEvents.PowerModeChanged += PowerChanged;
        if (Report is null || DateTime.Now - Report.FetchedAt > NormalInterval || Stale) _ = RefreshAsync();
        else Schedule(NormalInterval);
    }

    internal void Stop()
    {
        if (_listeners == 0 || --_listeners != 0) return;
        _timer.Stop();
        CancelLoad();
        NetworkChange.NetworkAvailabilityChanged -= NetworkChanged;
        SystemEvents.PowerModeChanged -= PowerChanged;
    }

    internal async Task RefreshAsync()
    {
        if (!Active || _city.Length == 0 || _load is not null) return;
        if (_rateLimitUntil is { } until && until > DateTimeOffset.UtcNow)
        {
            Schedule(until - DateTimeOffset.UtcNow);
            return;
        }
        _timer.Stop();
        using var load = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        _load = load;
        TimeSpan next;
        try
        {
            var report = await _service.FetchAsync(_city, load.Token);
            if (!ReferenceEquals(load, _load)) return;
            Report = report;
            ErrorKey = null;
            _failures = 0;
            _rateLimitUntil = null;
            next = NormalInterval;
        }
        catch (Exception ex) when (ex is OperationCanceledException || WeatherService.IsProviderFailure(ex))
        {
            if (!ReferenceEquals(load, _load)) return;
            ErrorKey = ex is WeatherCityNotFoundException ? "WxCityNotFound" : "WxUnavailable";
            var requested = (ex as WeatherRateLimitException)?.Delay;
            _rateLimitUntil = requested is { } delay ? DateTimeOffset.UtcNow + delay : null;
            next = ex is WeatherCityNotFoundException ? NormalInterval : RetryDelay(++_failures, requested);
        }
        finally
        {
            if (ReferenceEquals(load, _load)) _load = null;
        }
        Schedule(next);
        Updated?.Invoke();
    }

    internal static TimeSpan RetryDelay(int failures, TimeSpan? retryAfter = null)
    {
        var backoff = TimeSpan.FromSeconds(Math.Min(300, 5 * (1 << Math.Clamp(failures - 1, 0, 6))));
        return retryAfter > backoff ? retryAfter.Value : backoff;
    }

    internal static string UpdatedStamp(WeatherReport report, bool stale)
    {
        var time = report.FetchedAt.ToString("g", CultureInfo.GetCultureInfo(UiText.Get("CultureName")));
        var stamp = UiText.Format("WeatherUpdated", TimeFormat.Digits(time));
        return stale ? $"{UiText.Get("WeatherStale")} · {stamp}" : stamp;
    }

    private void CancelLoad()
    {
        var old = _load;
        _load = null;
        old?.Cancel();
    }

    private void Schedule(TimeSpan delay)
    {
        if (!Active) return;
        _timer.Stop();
        // DispatcherTimer accepts up to Int32.MaxValue milliseconds; long server delays are checked again on wake.
        _timer.Interval = delay < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1)
            : delay > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : delay;
        _timer.Start();
    }

    private void NetworkChanged(object? sender, NetworkAvailabilityEventArgs e) =>
        _dispatcher.BeginInvoke(() =>
        {
            if (!Active) return;
            if (e.IsAvailable)
            {
                Schedule(RetryDelay(Math.Min(_failures, 3)));
            }
            else
            {
                CancelLoad();
                ErrorKey = "WxUnavailable";
                Schedule(RetryDelay(++_failures));
                Updated?.Invoke();
            }
        });

    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) _dispatcher.BeginInvoke(() => Schedule(RetryDelay(_failures)));
    }
}
