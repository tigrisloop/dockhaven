using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Dockhaven.Services;

/// <summary>
/// Song lyrics from LRCLIB (a free community library). Only the title, artist, album and length of the song that
/// is playing go there, once per song, and only while lyrics are switched on.
/// </summary>
internal static class Lyrics
{
    /// <summary>A line and when it is sung; Seconds is -1 for lyrics without timing.</summary>
    internal sealed record Line(double Seconds, string Text);

    public static bool Enabled { get; set; } = true;

    private static readonly HttpClient Http = CreateClient();
    private static readonly ConcurrentDictionary<string, Line[]> Cache = [];
    private static readonly Regex Stamp = new(@"\[(\d+):(\d+(?:[.,]\d+)?)\]", RegexOptions.Compiled);
    private static readonly Regex ChannelPunctuation = new(@"[^\p{L}\p{M}\p{N}]", RegexOptions.Compiled);
    // "(Official Video)", "[Lyrics]", "ft. X" and the like keep songs from being found.
    private static readonly Regex Noise = new(@"\s*[\(\[][^)\]]*(official|video|lyric|audio|visuali[sz]er|remaster|hd|4k)[^)\]]*[\)\]]|\s*[-|]\s*topic$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Dockhaven (lyrics)");
        return client;
    }

    /// <summary>The lyrics of the song, or an empty list when there are none (or the library cannot be reached).</summary>
    public static async Task<Line[]> FindAsync(string title, string artist, string album, double seconds)
    {
        if (!Enabled) return [];
        (title, artist) = SearchMetadata(title, artist);
        if (title.Length == 0) return [];
        var key = $"{title}|{artist}|{album}|{Math.Round(seconds)}".ToLowerInvariant();
        if (Cache.TryGetValue(key, out var known)) return known;
        Line[] found = [];
        try
        {
            var query = $"track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}";
            if (album.Length > 0) query += "&album_name=" + Uri.EscapeDataString(album);
            if (seconds > 1) query += "&duration=" + (int)Math.Round(seconds);
            found = await Read($"https://lrclib.net/api/get?{query}");
            if (found.Length == 0)
            {
                var search = $"track_name={Uri.EscapeDataString(title)}";
                if (artist.Length > 0) search += $"&artist_name={Uri.EscapeDataString(artist)}";
                found = await Read($"https://lrclib.net/api/search?{search}", title, artist, seconds);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return []; // not cached: the next try may work
        }
        if (Cache.Count > 50) Cache.Clear();
        return Cache[key] = found;
    }

    internal static (string Title, string Artist) SearchMetadata(string title, string artist)
    {
        title = Noise.Replace(title, "").Trim();
        artist = Noise.Replace(artist, "").Trim();
        var split = new Regex(@"\s+[-–—]\s+").Split(title, 2);
        return split.Length == 2 && (artist.Length == 0 || MatchesArtist(split[0], artist))
            ? (split[1], split[0]) : (title, artist);
    }

    private static bool MatchesArtist(string titleArtist, string channel)
    {
        if (channel.Equals(titleArtist, StringComparison.OrdinalIgnoreCase)) return true;

        // YouTube can report an artist's channel handle in place of the artist name.
        var name = ChannelPunctuation.Replace(titleArtist, "").ToUpperInvariant();
        var handle = ChannelPunctuation.Replace(channel, "").ToUpperInvariant();
        return name.Length > 0 && (handle == name || handle == name + "VEVO" ||
            handle == name + "OFFICIAL" || handle == name + "OFFICIALCHANNEL");
    }

    private static async Task<Line[]> Read(string url, string title = "", string artist = "", double seconds = 0)
    {
        using var response = await Http.GetAsync(url);
        if (!response.IsSuccessStatusCode) return [];
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Array) return Pick(root);

        return root.EnumerateArray()
            .Where(item => SameText(item, "trackName", title) && (artist.Length == 0 || SameText(item, "artistName", artist)))
            .OrderBy(item => seconds > 1 && item.TryGetProperty("duration", out var value) && value.TryGetDouble(out var duration)
                ? Math.Abs(duration - seconds) : 0)
            .Select(Pick).FirstOrDefault(lines => lines.Length > 0) ?? [];

        static bool SameText(JsonElement item, string key, string expected) =>
            item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.String && string.Equals(value.GetString(), expected, StringComparison.OrdinalIgnoreCase);
    }

    private static Line[] Pick(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return [];
        string? Text(string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (Text("syncedLyrics") is { Length: > 0 } synced && Parse(synced) is { Length: > 0 } lines) return lines;
        return Text("plainLyrics") is { Length: > 0 } plain
            ? plain.Split('\n').Select(l => new Line(-1, l.Trim())).ToArray()
            : [];
    }

    /// <summary>LRC text: "[01:23.45] words", a line may carry several stamps.</summary>
    internal static Line[] Parse(string lrc)
    {
        var lines = new List<Line>();
        foreach (var raw in lrc.Split('\n'))
        {
            var stamps = Stamp.Matches(raw);
            if (stamps.Count == 0) continue;
            var text = Stamp.Replace(raw, "").Trim();
            foreach (Match stamp in stamps)
            {
                var seconds = int.Parse(stamp.Groups[1].Value, CultureInfo.InvariantCulture) * 60
                    + double.Parse(stamp.Groups[2].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
                lines.Add(new Line(seconds, text));
            }
        }
        return lines.OrderBy(l => l.Seconds).ToArray();
    }

    /// <summary>The line being sung at <paramref name="seconds"/>, or -1 before the first one.</summary>
    internal static int IndexAt(IReadOnlyList<Line> lines, double seconds)
    {
        var index = -1;
        for (var i = 0; i < lines.Count && lines[i].Seconds >= 0 && lines[i].Seconds <= seconds; i++) index = i;
        return index;
    }
}
