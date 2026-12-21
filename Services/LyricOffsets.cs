using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Dockhaven.Services;

/// <summary>
/// How many seconds a song's lyrics are late, set by the listener (up to 5 s either way; a minus sign means early). "Later" moves
/// the lyrics later, "earlier" moves them earlier. Kept in its own small file on this PC, not in the settings, because it names
/// songs: a shared settings backup never carries it. The newest song is last; past 300 songs the oldest is forgotten.
/// </summary>
internal static class LyricOffsets
{
    internal const double Limit = 5, Step = 0.5;
    private const int MaximumSongs = 300;
    private static readonly object Gate = new();
    private static OrderedDictionary<string, double>? _offsets;

    private static string FilePath => Path.Combine(DataFolder.Root, "lyric-offsets.json");

    internal static string KeyFor(string title, string artist) => Lyrics.Normalize(title) + "|" + Lyrics.Normalize(artist);

    internal static double Clamp(double seconds) => double.IsFinite(seconds) ? Math.Round(Math.Clamp(seconds, -Limit, Limit) / Step) * Step : 0;

    internal static double Get(string title, string artist)
    {
        lock (Gate) return Load().GetValueOrDefault(KeyFor(title, artist));
    }

    internal static void Set(string title, string artist, double seconds)
    {
        lock (Gate)
        {
            var offsets = Load();
            var key = KeyFor(title, artist);
            seconds = Clamp(seconds);
            offsets.Remove(key); // a song set again moves to the end, as the newest
            if (seconds != 0) offsets[key] = seconds;
            while (offsets.Count > MaximumSongs) offsets.RemoveAt(0);
            try
            {
                Directory.CreateDirectory(DataFolder.Root);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(new Dictionary<string, double>(offsets)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write($"Lyric offsets: {ex.Message}"); }
        }
    }

    private static OrderedDictionary<string, double> Load()
    {
        if (_offsets is not null) return _offsets;
        _offsets = [];
        try
        {
            if (File.Exists(FilePath) && new FileInfo(FilePath).Length < 256 * 1024 &&
                JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(FilePath)) is { } saved)
                foreach (var (key, value) in saved.TakeLast(MaximumSongs))
                    if (double.IsFinite(value) && Clamp(value) != 0) _offsets[key] = Clamp(value);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { AppLog.Write($"Lyric offsets: {ex.Message}"); }
        return _offsets;
    }

    /// <summary>Forget what was read (a test points the data folder somewhere else).</summary>
    internal static void Reset()
    {
        lock (Gate) _offsets = null;
    }
}
