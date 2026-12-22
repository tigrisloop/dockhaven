using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Windows;

namespace Dockhaven.Services;

/// <summary>
/// Finds the lyrics of a song, in this order: a .lrc file on this PC (nothing is sent) > the disk cache > LRCLIB "get" (title,
/// artist, album, length) > LRCLIB "search" (title and artist, best entry by artist and a length within 3 s) > once more with the raw
/// title when the cleaned one found nothing. At most three requests per song; two callers asking for the same song share one lookup.
/// While lyrics are off nothing happens at all, and switching them off cancels a lookup in flight. All its parts are parameters, so
/// tests give it a fake HTTP handler, a clock and a folder (no test calls the real LRCLIB).
/// </summary>
internal sealed class LyricsEngine
{
    private readonly LrclibClient _client;
    private readonly LyricsCache _cache;
    private readonly Func<string, string, Lyrics.Line[]> _local;
    private readonly ConcurrentDictionary<string, Lyrics.Result> _memory = [];
    private readonly ConcurrentDictionary<string, Lazy<Task<Lyrics.Result>>> _running = [];
    private readonly object _gate = new();
    private CancellationTokenSource _enabled = new();
    private bool _on;

    public LyricsEngine(LrclibClient client, LyricsCache cache, Func<string, string, Lyrics.Line[]>? local = null)
    {
        _client = client;
        _cache = cache;
        _local = local ?? ((_, _) => []);
        _enabled.Cancel(); // off until switched on
    }

    internal static LyricsEngine CreateDefault()
    {
        var handler = new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(8), PooledConnectionLifetime = TimeSpan.FromMinutes(10) };
        var client = new LrclibClient(handler, LrclibClient.UserAgentFor(AboutWindow.Version),
            appId: () => (Application.Current as App)?.FeaturePreferences.Current.LrclibAppId);
        return new LyricsEngine(client, new LyricsCache(Path.Combine(DataFolder.Root, "lyrics-cache")), LocalLyrics.Find);
    }

    /// <summary>Lyrics on or off. Off cancels every lookup that is running.</summary>
    internal bool Enabled
    {
        get { lock (_gate) return _on; }
        set
        {
            lock (_gate)
            {
                if (value == _on) return;
                _on = value;
                if (value) _enabled = new CancellationTokenSource();
                else _enabled.Cancel();
            }
        }
    }

    /// <summary>Forgets every kept answer, on disk and in memory (Settings: "Clear lyrics cache"). Returns how many files went.</summary>
    internal int ClearCache()
    {
        _memory.Clear();
        return _cache.Clear();
    }

    internal LyricsCache Cache => _cache;

    /// <summary>The lyrics of the song. Never throws: a failure is <see cref="Lyrics.Status.Unavailable"/> and is not remembered.</summary>
    internal async Task<Lyrics.Result> LookupAsync(string? title, string? artist, string? album, double seconds, string? player = null)
    {
        CancellationToken token;
        lock (_gate)
        {
            if (!_on) return Lyrics.Result.Unavailable;
            token = _enabled.Token;
        }
        var (cleanTitle, cleanArtist) = TrackTitle.Clean(title, artist, TrackTitle.IsBrowserPlayer(player));
        if (cleanTitle.Length == 0) return Lyrics.Result.NotFound;
        var key = LyricsCache.Key(cleanArtist, cleanTitle, seconds);
        if (_memory.TryGetValue(key, out var known))
        {
            _ = Task.Run(() => _cache.TryGet(key)); // still in use: the copy on disk keeps its 30 days
            return known;
        }

        var rawTitle = TrackTitle.Tidy(title);
        var lazy = _running.GetOrAdd(key, _ => new Lazy<Task<Lyrics.Result>>(() => RunAsync(key, cleanTitle, cleanArtist, rawTitle, TrackTitle.Tidy(album), seconds, token)));
        try { return await lazy.Value.ConfigureAwait(false); }
        finally { _running.TryRemove(new KeyValuePair<string, Lazy<Task<Lyrics.Result>>>(key, lazy)); }
    }

    private async Task<Lyrics.Result> RunAsync(string key, string title, string artist, string rawTitle, string album, double seconds, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var local = await Task.Run(() => _local(title, artist), token).ConfigureAwait(false);
            if (local.Length > 0) return Remember(key, new Lyrics.Result(Lyrics.Status.Found, local));

            if (_cache.TryGet(key) is { } kept) return kept.Status == Lyrics.Status.NotFound ? kept : Remember(key, kept);

            token.ThrowIfCancellationRequested();
            var result = await FromLibraryAsync(title, artist, rawTitle, album, seconds, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested(); // lyrics were switched off while waiting: the answer is dropped
            // Offline: lyrics kept for this song under another length (a player can still report the last song's) are better than none.
            if (result.Status == Lyrics.Status.Unavailable)
                return LyricsCache.AnyLength(key) is { } any && _cache.TryGet(any) is { Status: not Lyrics.Status.NotFound } other ? other : result;
            _cache.Put(key, result);
            return result.Status == Lyrics.Status.NotFound ? result : Remember(key, result);
        }
        catch (OperationCanceledException) { return Lyrics.Result.Unavailable; }
        catch (Exception ex)
        {
            AppLog.Write($"Lyrics lookup failed: {ex.GetType().Name}: {ex.Message}");
            return Lyrics.Result.Unavailable;
        }
    }

    private Lyrics.Result Remember(string key, Lyrics.Result result)
    {
        if (_memory.Count >= 50) _memory.Clear();
        _memory[key] = result;
        return result;
    }

    private async Task<Lyrics.Result> FromLibraryAsync(string title, string artist, string rawTitle, string album, double seconds, CancellationToken token)
    {
        // 1. the exact track (LRCLIB needs an artist for this one)
        if (artist.Length > 0)
        {
            var exact = await _client.GetAsync(title, artist, album, seconds, token).ConfigureAwait(false);
            if (exact.Outcome == LrclibClient.Outcome.Failed) return Lyrics.Result.Unavailable;
            if (exact.Outcome == LrclibClient.Outcome.Found && ToResult(exact.Records[0]) is { } hit) return hit;
        }
        // 2. the library's own search by title and artist
        var found = await _client.SearchAsync(title, artist, null, token).ConfigureAwait(false);
        if (found.Outcome == LrclibClient.Outcome.Failed) return Lyrics.Result.Unavailable;
        if (found.Outcome == LrclibClient.Outcome.Found && Pick(found.Records, title, artist, seconds) is { } picked) return picked;
        // 3. once more with the title as the player gave it, then stop
        if (rawTitle.Length > 0 && !rawTitle.Equals(title, StringComparison.OrdinalIgnoreCase))
        {
            var again = await _client.SearchAsync(null, null, rawTitle, token).ConfigureAwait(false);
            if (again.Outcome == LrclibClient.Outcome.Failed) return Lyrics.Result.Unavailable;
            if (again.Outcome == LrclibClient.Outcome.Found && Pick(again.Records, title, artist, seconds) is { } last) return last;
        }
        return Lyrics.Result.NotFound;
    }

    private static Lyrics.Result? Pick(IReadOnlyList<LrclibClient.Record> records, string title, string artist, double seconds)
    {
        var chosen = Lyrics.Choose(records.Select(r => new Lyrics.Candidate(r.Track, r.Artist, r.Duration, r.Synced, r.Plain, r.Instrumental, r.HasWordSync, r.LyricsFile)), title, artist, seconds);
        return chosen is null ? null : ToResult(records.First(r => r.Track == chosen.Track && r.Artist == chosen.Artist && r.Duration == chosen.Duration
            && r.Synced == chosen.Synced && r.Plain == chosen.Plain));
    }

    /// <summary>The record as a result: word times from the Lyricsfile when the library says it has them, else the timed lines, else the plain text.</summary>
    internal static Lyrics.Result? ToResult(LrclibClient.Record record)
    {
        Lyrics.Line[] lines = [];
        if (record.HasWordSync) lines = LyricsFile.Read(record.LyricsFile);
        if (lines.Length == 0) lines = Lyrics.Lines(record.Synced, record.Plain);
        if (lines.Length > 0) return new Lyrics.Result(Lyrics.Status.Found, lines);
        return record.Instrumental ? Lyrics.Result.Instrumental : null;
    }
}
