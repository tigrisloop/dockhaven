using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Windows.Threading;
using Dockhaven.Services.Widgets;
using Microsoft.Win32;

namespace Dockhaven.Services;

/// <summary>Shares the current prayer schedule and its retries between the card and the reminder.</summary>
internal static class PrayerSchedule
{
    internal sealed record CachedSchedule(string Key, string TimeZone, DateTimeOffset SavedUtc,
        Dictionary<string, TimeSpan> Times, CityResult? Place = null)
    {
        internal bool Matches(string key, string timeZone, DateTime day) =>
            Key == key && TimeZone == timeZone && IsDay(key, day) && Complete(Times);
    }

    private sealed class Entry(string key, string zone)
    {
        internal readonly string Key = key;
        internal readonly string Zone = zone;
        internal readonly CancellationTokenSource Lifetime = new();
        internal readonly Dictionary<Subscription, (Func<bool> IsCurrent, Action Sync)> Consumers = new();
        internal readonly DispatcherTimer Retry = new(DispatcherPriority.Background);
        internal CachedSchedule? Cache;
        internal CityResult? Place;
        internal Func<CancellationToken, Task<Dictionary<string, TimeSpan>>>? Fetch;
        internal Task<Dictionary<string, TimeSpan>>? Attempt;
        internal Exception? Failure;
        internal int RetryCount;
    }

    private sealed class Subscription(Entry entry) : IDisposable
    {
        public void Dispose()
        {
            if (!entry.Consumers.Remove(this) || entry.Consumers.Count != 0) return;
            Entries.Remove((entry.Key, entry.Zone));
            entry.Retry.Stop();
            entry.Lifetime.Cancel();
            entry.Lifetime.Dispose();
            if (Entries.Count == 0) StopWatching();
        }
    }

    private static readonly Dictionary<(string Key, string Zone), Entry> Entries = new();
    private static Dispatcher? _dispatcher;
    private static DispatcherTimer? _wake;
    private static DispatcherTimer? _midnight;

    internal static event Action<string>? Refreshed;

    internal static string KeyFor(DateTime day, string? city, string? country, string location) =>
        FormattableString.Invariant($"{day:yyyyMMdd}|{KeyPart(city)}|{KeyPart(country)}|{PrayerTimes.Method}|{PrayerTimes.Hanafi}|{KeyPart(location)}");

    private static string KeyPart(string? text) => (text ?? "").Trim().Replace("%", "%25").Replace("|", "%7C");

    internal static string LocationKey(CityResult? location) => location is null ? "" : FormattableString.Invariant(
        $"{KeyPart(location.Name)}|{KeyPart(location.Region ?? "")}|{KeyPart(location.Country)}|{KeyPart(location.CountryCode ?? "")}|{location.Latitude:R}|{location.Longitude:R}");

    internal static TimeSpan NextRetryDelay(int attempt) => attempt switch
    {
        0 => TimeSpan.FromSeconds(15),
        1 => TimeSpan.FromMinutes(1),
        2 => TimeSpan.FromMinutes(5),
        _ => TimeSpan.FromMinutes(15)
    };

    // PrayerTimes.FetchAsync reads preferences after geocoding. Capture them before starting a
    // shared request, so changing a method or selected place during that lookup cannot mix settings.
    internal static Func<CancellationToken, Task<Dictionary<string, TimeSpan>>> CreateFetch(
        string key, DateTime day, string? city, string? country, CityResult? location)
    {
        city = (city ?? "").Trim();
        country = (country ?? "").Trim();
        var method = PrayerTimes.Method;
        var school = PrayerTimes.Hanafi ? 1 : 0;
        var zoneId = TimeZoneInfo.Local.Id;

        return async token =>
        {
            // Watch normally created the entry; if it is gone (time zone or settings changed meanwhile) just fetch without sharing the place.
            Entries.TryGetValue((key, zoneId), out var entry);
            var place = CityResult.Clean(entry?.Place ?? entry?.Cache?.Place);
            if (place is null && location is { } selected && MatchesPlace(selected, city, country)) place = selected;
            if (place is null)
            {
                var places = await CitySearch.SearchAsync(city, arabic: false, token);
                // Prefer a match in the chosen country, otherwise the first usable result (as the earlier lookup did).
                var usable = places.Where(HasCoordinates).ToList();
                place = usable.FirstOrDefault(candidate => country.Length == 0 || MatchesCountry(candidate, country))
                    ?? usable.FirstOrDefault()
                    ?? throw new InvalidOperationException("Place not found.");
                token.ThrowIfCancellationRequested();
            }
            if (entry is not null) entry.Place = place;

            var url = "https://api.aladhan.com/v1/timings/" + day.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)
                + FormattableString.Invariant($"?latitude={place.Latitude:0.0000}&longitude={place.Longitude:0.0000}&method={method}&school={school}");
            var json = await WidgetHttp.Client.GetStringAsync(url, token);
            var times = PrayerTimes.ToLocalTimes(PrayerTimes.ParseTimings(json), day, PrayerTimes.ParseTimeZoneId(json));
            token.ThrowIfCancellationRequested();
            return times;
        };
    }

    /// <summary>The precise place from the settings, only while it is the one named by <paramref name="city"/>/<paramref name="country"/> (one source for key and fetch).</summary>
    internal static CityResult? LocationFor(CityResult? selected, string? city, string? country) =>
        selected is not null && MatchesPlace(selected, (city ?? "").Trim(), (country ?? "").Trim()) ? selected : null;

    internal static bool MatchesPlace(CityResult place, string city, string country) =>
        string.Equals(place.Name, city, StringComparison.OrdinalIgnoreCase)
        && (country.Length == 0 || MatchesCountry(place, country)) && HasCoordinates(place);

    private static bool HasCoordinates(CityResult place) => Math.Abs(place.Latitude) <= 90 && Math.Abs(place.Longitude) <= 180;

    private static bool MatchesCountry(CityResult place, string country)
    {
        if (string.Equals(place.Country, country, StringComparison.OrdinalIgnoreCase)
            || string.Equals(place.CountryCode, country, StringComparison.OrdinalIgnoreCase))
            return true;
        // The geocoder can return an Arabic country name for a city typed in Arabic.
        if (place.CountryCode.Length != 2) return false;
        try
        {
            var region = new RegionInfo(place.CountryCode);
            return string.Equals(region.EnglishName, country, StringComparison.OrdinalIgnoreCase)
                || string.Equals(region.NativeName, country, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
    }

    // All entries, timers and cache publication belong to the consumers' UI dispatcher.
    internal static IDisposable Watch(string key, Func<bool> isCurrent, Action sync)
    {
        if (Entries.Count == 0) StartWatching();
        _dispatcher!.VerifyAccess();
        var zone = TimeZoneInfo.Local.Id;
        if (!Entries.TryGetValue((key, zone), out var entry))
        {
            entry = new Entry(key, zone);
            entry.Cache = ReadCache(key, entry.Zone);
            entry.Retry.Tick += (_, _) => Retry(entry);
            Entries.Add((key, zone), entry);
        }

        var subscription = new Subscription(entry);
        entry.Consumers.Add(subscription, (isCurrent, sync));
        return subscription;
    }

    internal static CachedSchedule? TryGetCached(string key) =>
        Entries.TryGetValue((key, TimeZoneInfo.Local.Id), out var entry) && entry.Cache is { } cache
        && cache.Matches(key, TimeZoneInfo.Local.Id, DateTime.Today) ? cache : null;

    internal static Task<Dictionary<string, TimeSpan>> GetAsync(string key,
        Func<CancellationToken, Task<Dictionary<string, TimeSpan>>> fetch, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        _dispatcher?.VerifyAccess();
        if (!Entries.TryGetValue((key, TimeZoneInfo.Local.Id), out var entry) || !IsCurrent(entry))
            throw new OperationCanceledException("The prayer settings changed.");
        entry.Fetch ??= fetch;
        if (TryGetCached(key) is { } cache) return Task.FromResult(cache.Times);
        if (entry.Attempt is { } attempt) return attempt.WaitAsync(token);
        if (entry.Failure is { } failure) return Task.FromException<Dictionary<string, TimeSpan>>(failure);
        return StartAttempt(entry).WaitAsync(token);
    }

    private static bool IsCurrent(Entry entry) =>
        Entries.TryGetValue((entry.Key, entry.Zone), out var current) && current == entry
        && entry.Zone == TimeZoneInfo.Local.Id && IsDay(entry.Key, DateTime.Today)
        && entry.Consumers.Values.Any(consumer => consumer.IsCurrent());

    private static bool IsDay(string key, DateTime day) =>
        key.StartsWith(day.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "|", StringComparison.Ordinal);

    private static bool Complete(Dictionary<string, TimeSpan>? times) =>
        times is not null && PrayerTimes.Fields.All(field => times.TryGetValue(field, out var time)
            && time >= TimeSpan.Zero && time < TimeSpan.FromDays(1));

    internal static bool IsFetchFailure(Exception ex) => ex is HttpRequestException or OperationCanceledException
        or IOException or InvalidDataException or JsonException or KeyNotFoundException or FormatException or InvalidOperationException
        or ArgumentOutOfRangeException;

    private static Task<Dictionary<string, TimeSpan>> StartAttempt(Entry entry)
    {
        var completion = new TaskCompletionSource<Dictionary<string, TimeSpan>>(TaskCreationOptions.RunContinuationsAsynchronously);
        entry.Attempt = completion.Task;
        _ = RunAttemptAsync(entry, completion, entry.Lifetime.Token);
        return completion.Task;
    }

    private static async Task RunAttemptAsync(Entry entry, TaskCompletionSource<Dictionary<string, TimeSpan>> completion, CancellationToken lifetime)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        Dictionary<string, TimeSpan> times;
        try
        {
            // Yield to the dispatcher so both consumers can join even if the fetch fails synchronously.
            await Dispatcher.Yield(DispatcherPriority.Background);
            timeout.Token.ThrowIfCancellationRequested();
            if (!IsCurrent(entry)) throw new OperationCanceledException("The prayer settings changed.");
            times = await entry.Fetch!(timeout.Token).WaitAsync(timeout.Token);
            if (!Complete(times)) throw new InvalidDataException("Incomplete prayer schedule.");
        }
        catch (Exception ex)
        {
            entry.Attempt = null;
            if (!IsCurrent(entry))
            {
                completion.TrySetCanceled();
                return;
            }

            entry.Failure = ex;
            completion.TrySetException(ex);
            // Background retries may have no waiting consumers.
            _ = completion.Task.Exception;
            entry.Retry.Interval = NextRetryDelay(entry.RetryCount);
            entry.RetryCount = Math.Min(entry.RetryCount + 1, 3);
            entry.Retry.Start();
            return;
        }

        entry.Attempt = null;
        if (!IsCurrent(entry))
        {
            completion.TrySetCanceled();
            return;
        }

        entry.Failure = null;
        entry.RetryCount = 0;
        var cache = new CachedSchedule(entry.Key, entry.Zone, DateTimeOffset.UtcNow, times, entry.Place);
        entry.Cache = cache;
        WriteCache(cache);
        completion.TrySetResult(times);
        Refreshed?.Invoke(entry.Key);
    }

    private static void Retry(Entry entry)
    {
        entry.Retry.Stop();
        if (entry.Attempt is null && entry.Fetch is not null && IsCurrent(entry)) StartAttempt(entry);
    }

    private static void StartWatching()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        _wake = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _wake.Tick += (_, _) =>
        {
            _wake.Stop();
            TimeZoneInfo.ClearCachedData();
            SyncConsumers();
            foreach (var entry in Entries.Values)
            {
                entry.RetryCount = 0;
                Retry(entry);
            }
            SetMidnightTimer();
        };
        _midnight = new DispatcherTimer(DispatcherPriority.Background);
        _midnight.Tick += (_, _) => { SyncConsumers(); SetMidnightTimer(); };
        SetMidnightTimer();
        NetworkChange.NetworkAvailabilityChanged += NetworkChanged;
        SystemEvents.PowerModeChanged += PowerChanged;
        SystemEvents.TimeChanged += TimeChanged;
    }

    private static void StopWatching()
    {
        NetworkChange.NetworkAvailabilityChanged -= NetworkChanged;
        SystemEvents.PowerModeChanged -= PowerChanged;
        SystemEvents.TimeChanged -= TimeChanged;
        _wake?.Stop();
        _midnight?.Stop();
        _wake = null;
        _midnight = null;
        _dispatcher = null;
    }

    private static void SyncConsumers()
    {
        foreach (var consumer in Entries.Values.SelectMany(entry => entry.Consumers).ToArray())
            consumer.Value.Sync();
    }

    private static void SetMidnightTimer()
    {
        if (_midnight is not { } timer) return;
        timer.Stop();
        var now = DateTime.Now;
        timer.Interval = now.Date.AddDays(1) - now;
        timer.Start();
    }

    private static void NetworkChanged(object? sender, NetworkAvailabilityEventArgs args)
    {
        if (args.IsAvailable) QueueWake();
    }

    private static void PowerChanged(object sender, PowerModeChangedEventArgs args)
    {
        if (args.Mode == PowerModes.Resume) QueueWake();
    }

    private static void TimeChanged(object? sender, EventArgs args) => QueueWake();

    internal static void QueueWake()
    {
        var dispatcher = _dispatcher;
        var timer = _wake;
        if (dispatcher is null || dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(() =>
        {
            if (timer is null || timer != _wake) return;
            if (timer.IsEnabled) return;
            foreach (var entry in Entries.Values) entry.Retry.Stop();
            timer.Start();
        });
    }

    private static string CachePath => Path.Combine(App.DataDirectory, "prayer-cache.json");

    private static CachedSchedule? ReadCache(string key, string zone)
    {
        if (App.Current is not App app || !app.Dispatcher.CheckAccess()) return null;
        try
        {
            var cache = JsonSerializer.Deserialize<CachedSchedule>(File.ReadAllText(CachePath));
            return cache is not null && cache.Matches(key, zone, DateTime.Today) ? cache : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static void WriteCache(CachedSchedule cache)
    {
        if (App.Current is not App app || !app.Dispatcher.CheckAccess()) return;
        try
        {
            var path = CachePath;
            Directory.CreateDirectory(App.DataDirectory);
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(cache));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The in-memory schedule is still available.
        }
    }
}

