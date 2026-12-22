using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Dockhaven.Services;

/// <summary>
/// Lyrics already found (or not found) kept on this PC, so a song is asked about once: one small file per song in
/// <c>lyrics-cache</c> inside the data folder, keyed by the cleaned artist, title and length. At most 50 MB, the oldest files go
/// first. "No lyrics" is remembered for 24 hours, found lyrics until 30 days after they were last used. Time comes from a clock parameter (tests set it).
/// </summary>
internal sealed class LyricsCache
{
    internal const long DefaultMaximumBytes = 50L * 1024 * 1024;
    internal static readonly TimeSpan NotFoundLifetime = TimeSpan.FromHours(24), FoundLifetime = TimeSpan.FromDays(30);
    private const long MaximumEntryBytes = 1024 * 1024;

    private readonly string _folder;
    private readonly Func<DateTimeOffset> _clock;
    private readonly long _maximumBytes;
    private readonly object _gate = new();
    private int _writes;

    public LyricsCache(string folder, Func<DateTimeOffset>? clock = null, long maximumBytes = DefaultMaximumBytes)
    {
        _folder = folder;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _maximumBytes = maximumBytes;
    }

    /// <summary>Artist, title and length of the song in one comparable form (letters and digits of any script; never sent anywhere).</summary>
    internal static string Key(string artist, string title, double seconds) =>
        Lyrics.Normalize(artist) + "|" + Lyrics.Normalize(title) + "|" + (seconds > 1 ? (long)Math.Round(seconds) : 0);

    private string PathFor(string key) => Path.Combine(_folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32] + ".json");

    private sealed record Stored(int V, string Key, long At, string Status, StoredLine[]? Lines);
    private sealed record StoredLine(double S, string T, StoredWord[]? W);
    private sealed record StoredWord(double S, string T);

    /// <summary>
    /// The kept answer for the song, or null when there is none or it has expired (an expired file is deleted). Players report
    /// lengths a second or two apart from one play to the next, so found lyrics of a length within 3 s count as the same song
    /// (also offline). Using found lyrics gives them another 30 days.
    /// </summary>
    internal Lyrics.Result? TryGet(string key)
    {
        if (TryRead(key) is { } exact) return exact;
        var split = key.LastIndexOf('|');
        if (split < 0 || !long.TryParse(key.AsSpan(split + 1), out var seconds) || seconds <= 0) return null;
        for (var off = 1; off <= 3; off++)
            foreach (var near in new[] { seconds - off, seconds + off })
                if (near > 0 && TryRead(key[..(split + 1)] + near) is { Status: not Lyrics.Status.NotFound } close) return close;
        return null;
    }

    private Lyrics.Result? TryRead(string key)
    {
        try
        {
            lock (_gate)
            {
                var path = PathFor(key);
                var info = new FileInfo(path);
                if (!info.Exists) return null;
                if (info.Length > MaximumEntryBytes * 2) { info.Delete(); return null; }
                var stored = JsonSerializer.Deserialize<Stored>(File.ReadAllText(path));
                if (stored is null || stored.V != 1 || stored.Key != key) { info.Delete(); return null; }
                var status = stored.Status switch
                {
                    "found" => Lyrics.Status.Found,
                    "instrumental" => Lyrics.Status.Instrumental,
                    "none" => Lyrics.Status.NotFound,
                    _ => (Lyrics.Status?)null
                };
                var age = _clock() - DateTimeOffset.FromUnixTimeSeconds(stored.At);
                if (status is null || age < TimeSpan.Zero || age > (status == Lyrics.Status.NotFound ? NotFoundLifetime : FoundLifetime)) { info.Delete(); return null; }
                var lines = (stored.Lines ?? []).Take(5000).Select(l => new Lyrics.Line(l.S, l.T ?? "",
                    l.W is { Length: > 0 } words ? words.Take(200).Select(w => new Lyrics.Word(w.S, w.T ?? "")).ToArray() : null)).ToArray();
                if (status == Lyrics.Status.Found && lines.Length == 0) { info.Delete(); return null; }
                // At most one write a day per song.
                if (status != Lyrics.Status.NotFound && age > TimeSpan.FromDays(1))
                {
                    try
                    {
                        var used = stored with { At = _clock().ToUnixTimeSeconds() };
                        WriteLocked(path, JsonSerializer.Serialize(used));
                        // The "length unknown" copy is kept as long as the song is.
                        if (AnyLength(key) is { } any) WriteLocked(PathFor(any), JsonSerializer.Serialize(used with { Key = any }));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write($"Lyrics cache renew: {ex.Message}"); } // the lyrics were read: they still show
                }
                return new Lyrics.Result(status.Value, lines);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            AppLog.Write($"Lyrics cache read: {ex.Message}");
            return null;
        }
    }

    private static void WriteLocked(string path, string json)
    {
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, json);
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>The same song's key for an unknown length, or null when the key has no length to drop.</summary>
    internal static string? AnyLength(string key)
    {
        var split = key.LastIndexOf('|');
        return split >= 0 && long.TryParse(key.AsSpan(split + 1), out var seconds) && seconds > 0 ? key[..(split + 1)] + "0" : null;
    }

    /// <summary>Keeps a found, instrumental or "no lyrics" answer. Nothing else (a failed request) is ever kept.</summary>
    internal void Put(string key, Lyrics.Result result)
    {
        if (result.Status is not (Lyrics.Status.Found or Lyrics.Status.Instrumental or Lyrics.Status.NotFound)) return;
        try
        {
            var stored = new Stored(1, key, _clock().ToUnixTimeSeconds(),
                result.Status switch { Lyrics.Status.Found => "found", Lyrics.Status.Instrumental => "instrumental", _ => "none" },
                result.Status == Lyrics.Status.Found
                    ? result.Lines.Select(l => new StoredLine(l.Seconds, l.Text, l.Words?.Select(w => new StoredWord(w.Seconds, w.Text)).ToArray())).ToArray()
                    : null);
            var json = JsonSerializer.Serialize(stored);
            if (json.Length > MaximumEntryBytes) return;
            lock (_gate)
            {
                Directory.CreateDirectory(_folder);
                WriteLocked(PathFor(key), json);
                // Also under "length unknown": what a later play falls back on when its length is off and there is no network.
                if (result.Status != Lyrics.Status.NotFound && AnyLength(key) is { } any)
                    WriteLocked(PathFor(any), JsonSerializer.Serialize(stored with { Key = any }));
                if (++_writes % 10 == 1) TrimLocked();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write($"Lyrics cache write: {ex.Message}"); }
    }

    /// <summary>Deletes files unused for 30 days, then the oldest until the folder is within its limit.</summary>
    internal void Trim()
    {
        lock (_gate) TrimLocked();
    }

    private void TrimLocked()
    {
        try
        {
            if (!Directory.Exists(_folder)) return;
            var files = new DirectoryInfo(_folder).EnumerateFiles("*.json").OrderBy(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal).ToList();
            var total = files.Sum(f => f.Length);
            var oldest = DateTime.UtcNow - FoundLifetime; // file times are real ones
            foreach (var file in files)
            {
                if (total <= _maximumBytes && file.LastWriteTimeUtc >= oldest) break;
                total -= file.Length;
                file.Delete();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write($"Lyrics cache trim: {ex.Message}"); }
    }

    /// <summary>The size of everything kept, in bytes.</summary>
    internal long Size()
    {
        try { return Directory.Exists(_folder) ? new DirectoryInfo(_folder).EnumerateFiles().Sum(f => f.Length) : 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>Deletes every kept answer (the "Clear lyrics cache" button). Returns how many files went.</summary>
    internal int Clear()
    {
        var count = 0;
        try
        {
            lock (_gate)
            {
                if (!Directory.Exists(_folder)) return 0;
                foreach (var file in new DirectoryInfo(_folder).EnumerateFiles())
                {
                    try { file.Delete(); count++; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write($"Lyrics cache clear: {ex.Message}"); }
        return count;
    }
}
