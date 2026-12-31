using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Dockhaven.Services;

/// <summary>
/// screen-time.json: per day the seconds each program was in front, the daily limits and which reminders were already shown.
/// Program names, days and seconds only: never a window title, a path or a web address. At most <see cref="KeepDays"/> days.
/// It names what a person uses, so it is in no backup, report or sync (<see cref="SettingsBackup.Files"/> does not list it),
/// and it is not app-usage.json, which counts launches and has its own Clear. Nothing is read until something asks.
/// </summary>
internal sealed class ScreenTimeStore(string path)
{
    internal const int KeepDays = 30, MaxApps = 500, MaxName = 100, MaxLimit = 24 * 60;
    private const double DaySeconds = 24 * 60 * 60;
    private const string DayFormat = "yyyy-MM-dd";

    private sealed class Data
    {
        public Dictionary<string, Dictionary<string, double>> Days { get; set; } = [];
        public Dictionary<string, int> Limits { get; set; } = [];       // minutes a day
        public Dictionary<string, string> Reminded { get; set; } = [];  // the day of the last reminder
    }

    private static ScreenTimeStore? _shared;
    internal static ScreenTimeStore Shared => _shared ??= new(Path.Combine(Dockhaven.App.DataDirectory, "screen-time.json"));

    private Data? _data;
    private DateOnly? _newest; // the newest day the file held when it was read
    private bool _dirty;
    private Data Loaded => _data ??= Load();

    internal void Add(string app, DateOnly day, double seconds)
    {
        if (seconds <= 0 || app.Length == 0) return;
        var key = Key(day);
        if (!Loaded.Days.TryGetValue(key, out var apps)) Loaded.Days[key] = apps = Names<double>();
        if (apps.Count >= MaxApps && !apps.ContainsKey(app)) return;
        apps[app] = Math.Min(DaySeconds, apps.GetValueOrDefault(app) + seconds);
        _dirty = true;
    }

    internal double Seconds(string app, DateOnly day) => Loaded.Days.GetValueOrDefault(Key(day))?.GetValueOrDefault(app) ?? 0;

    internal IReadOnlyList<DateOnly> Days() => Loaded.Days.Keys.Select(Day).OfType<DateOnly>().Order().ToList();

    /// <summary>Seconds per program over the days from <paramref name="from"/> to <paramref name="to"/>, both included.</summary>
    internal Dictionary<string, double> Totals(DateOnly from, DateOnly to)
    {
        var totals = Names<double>();
        foreach (var (key, apps) in Loaded.Days)
            if (Day(key) is { } day && day >= from && day <= to)
                foreach (var (app, seconds) in apps) totals[app] = totals.GetValueOrDefault(app) + seconds;
        return totals;
    }

    internal IReadOnlyDictionary<string, int> Limits => Loaded.Limits;

    internal int Limit(string app) => Loaded.Limits.GetValueOrDefault(app);

    /// <summary>Minutes a day; 0 removes the limit.</summary>
    internal void SetLimit(string app, int minutes)
    {
        if (minutes <= 0) Loaded.Limits.Remove(app);
        else Loaded.Limits[app] = Math.Min(minutes, MaxLimit);
        Loaded.Reminded.Remove(app); // a new limit may be said again today
        _dirty = true;
    }

    internal bool Reminded(string app, DateOnly day) => Loaded.Reminded.GetValueOrDefault(app) == Key(day);

    internal void MarkReminded(string app, DateOnly day)
    {
        Loaded.Reminded[app] = Key(day);
        _dirty = true;
    }

    /// <summary>Removes the days that are too old and writes that, also while nothing is recorded any more.</summary>
    internal bool Expire(DateOnly today)
    {
        _dirty |= Prune(today);
        return Save(today);
    }

    /// <summary>Writes what changed. False when it could not be written.</summary>
    internal bool Save(DateOnly today)
    {
        if (!_dirty) return true;
        if (UnreadableFile.Holds(path)) return false;
        Prune(today);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(Loaded));
            File.Move(path + ".tmp", path, true);
            _dirty = false;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Screen time could not be saved: " + ex.GetType().Name);
            return false;
        }
    }

    /// <summary>Forgets every recorded time, with the copies of a damaged file. The limits are the person's settings and stay. False when a file could not be removed.</summary>
    internal bool Clear()
    {
        var limits = Loaded.Limits;
        try
        {
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + "*"))
                File.Delete(file);
        }
        catch (DirectoryNotFoundException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        _data = new Data { Limits = limits, Reminded = Names<string>() };
        _dirty = limits.Count > 0;
        return Save(DateOnly.FromDateTime(DateTime.Now));
    }

    // At most KeepDays days: none older than that, and no more than that many (a clock once set ahead leaves days in the future).
    // A today far past everything recorded is more likely a wrong clock than a long absence: then nothing goes for its age.
    private bool Prune(DateOnly today)
    {
        var before = Loaded.Days.Count;
        var farAhead = _newest is { } newest && today.DayNumber - newest.DayNumber > KeepDays;
        var oldest = farAhead ? DateOnly.MinValue : today.AddDays(1 - KeepDays);
        var keep = Loaded.Days.Keys.Where(key => Day(key) >= oldest).OrderDescending(StringComparer.Ordinal).Take(KeepDays).ToHashSet();
        foreach (var key in Loaded.Days.Keys.Where(key => !keep.Contains(key)).ToList()) Loaded.Days.Remove(key);
        return Loaded.Days.Count < before;
    }

    private Data Load()
    {
        var data = new Data { Limits = Names<int>(), Reminded = Names<string>() };
        try
        {
            if (!File.Exists(path)) return data;
            if (JsonSerializer.Deserialize<Data>(File.ReadAllText(path)) is not { } saved) { UnreadableFile.Keep(path); return data; }
            // The file is read as untrusted: only real days, sane numbers and names of a sane length come in.
            foreach (var (key, apps) in saved.Days ?? [])
            {
                if (Day(key) is null || apps is null) continue;
                var kept = data.Days[key] = Names<double>();
                foreach (var (app, seconds) in apps.Take(MaxApps))
                    if (Named(app) && seconds > 0) kept[app] = Math.Min(DaySeconds, seconds);
            }
            _newest = data.Days.Keys.Max(Day);
            foreach (var (app, minutes) in saved.Limits ?? [])
                if (Named(app) && minutes > 0) data.Limits[app] = Math.Min(minutes, MaxLimit);
            foreach (var (app, day) in saved.Reminded ?? [])
                if (Named(app) && day is not null && Day(day) is not null) data.Reminded[app] = day;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { UnreadableFile.Keep(path, ex); }
        return data;
    }

    private static bool Named(string app) => app.Length is > 0 and <= MaxName;
    private static Dictionary<string, T> Names<T>() => new(StringComparer.OrdinalIgnoreCase);
    private static string Key(DateOnly day) => day.ToString(DayFormat, CultureInfo.InvariantCulture);
    private static DateOnly? Day(string key) =>
        DateOnly.TryParseExact(key, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
}
