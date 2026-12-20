using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Dockhaven.Services;

/// <summary>
/// Song lyrics: a .lrc file in the Music folder first (nothing leaves the PC), then LRCLIB (a free community library). Only the title,
/// artist, album and length of the song that is playing go there, once per song, and only while lyrics are switched on.
/// </summary>
internal static class Lyrics
{
    /// <summary>One word of an "enhanced" LRC line and when it starts.</summary>
    internal sealed record Word(double Seconds, string Text);

    /// <summary>A line and when it is sung; Seconds is -1 for lyrics without timing. Words is set for enhanced LRC (word by word).</summary>
    internal sealed record Line(double Seconds, string Text, Word[]? Words = null);

    public static bool Enabled { get; set; } = true;

    private static readonly HttpClient Http = CreateClient();
    private static readonly ConcurrentDictionary<string, Line[]> Cache = [];
    private static readonly Regex Stamp = new(@"\[(\d+):(\d+(?:[.,]\d+)?)\]", RegexOptions.Compiled);
    private static readonly Regex ChannelPunctuation = new(@"[^\p{L}\p{M}\p{N}]", RegexOptions.Compiled);
    // "(Official Video)", "[Lyrics]", "ft. X" and the like keep songs from being found.
    private static readonly Regex Noise = new(@"\s*[\(\[][^)\]]*(official|video|lyric|audio|visuali[sz]er|remaster|hd|4k)[^)\]]*[\)\]]|\s*[-|]\s*topic$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 2 * 1024 * 1024 };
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
        Line[] found = await Task.Run(() => LocalLyrics.Find(title, artist));
        if (found.Length > 0) return Cache[key] = found;
        try
        {
            var query = $"track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}";
            if (album.Length > 0) query += "&album_name=" + Uri.EscapeDataString(album);
            if (seconds > 1) query += "&duration=" + (int)Math.Round(seconds);
            found = await Read($"https://lrclib.net/api/get?{query}");
            if (found.Length == 0)
            {
                // Any language: the library's own search by track name, then by the whole text; the best match is picked here.
                var search = $"track_name={Uri.EscapeDataString(title)}";
                if (artist.Length > 0) search += $"&artist_name={Uri.EscapeDataString(artist)}";
                found = await Read($"https://lrclib.net/api/search?{search}", title, artist, seconds);
                if (found.Length == 0)
                    found = await Read($"https://lrclib.net/api/search?q={Uri.EscapeDataString((title + " " + artist).Trim())}", title, artist, seconds);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return []; // not cached: the next try may work
        }
        if (Cache.Count > 50) Cache.Clear();
        return Cache[key] = found;
    }

    /// <summary>Letters and digits of any script, in one form: no accents or Arabic marks, no tatweel, Arabic letter variants joined.</summary>
    internal static string Normalize(string text)
    {
        var builder = new System.Text.StringBuilder(text.Length);
        foreach (var ch in text.Normalize(System.Text.NormalizationForm.FormKD))
        {
            if (ch == '\u0640' || char.GetUnicodeCategory(ch) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark) continue;
            if (!char.IsLetterOrDigit(ch)) continue;
            builder.Append(ch switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا', 'ى' or 'ئ' => 'ي', 'ة' => 'ه', 'ؤ' => 'و', 'ڤ' => 'ف', 'گ' or 'ڨ' => 'ك', 'پ' => 'ب', 'چ' => 'ج', 'ی' => 'ي', 'ک' => 'ك',
                _ => char.ToLowerInvariant(ch)
            });
        }
        return builder.ToString();
    }

    /// <summary>Same song name once marks, case, spacing and brackets are ignored; one inside the other counts when it is long enough to mean something.</summary>
    internal static bool SameName(string a, string b)
    {
        a = Normalize(a);
        b = Normalize(b);
        if (a.Length == 0 || b.Length == 0) return false;
        return a == b || (Math.Min(a.Length, b.Length) >= 4 && (a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal)));
    }

    /// <summary>A library entry: the track, its artist, its length and the two kinds of text.</summary>
    internal sealed record Candidate(string Track, string Artist, double Duration, string? Synced, string? Plain);

    /// <summary>
    /// The best entry for the song: the title must match; a length within a few seconds is preferred, then the artist, then timed
    /// text over plain. (Artists are often written in another script on the library, so the artist alone never rules an entry out.)
    /// </summary>
    internal static Candidate? Choose(IEnumerable<Candidate> items, string title, string artist, double seconds)
    {
        var matching = items.Where(item => SameName(item.Track, title) && (item.Synced is { Length: > 0 } || item.Plain is { Length: > 0 })).ToList();
        if (matching.Count == 0) return null;
        return matching
            .OrderBy(item => seconds > 1 && item.Duration > 0 && Math.Abs(item.Duration - seconds) > 6 ? 1 : 0)
            .ThenBy(item => artist.Length > 0 && SameName(item.Artist, artist) ? 0 : 1)
            .ThenBy(item => item.Synced is { Length: > 0 } ? 0 : 1)
            .ThenBy(item => seconds > 1 && item.Duration > 0 ? Math.Abs(item.Duration - seconds) : 0)
            .First();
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
        var chosen = Choose(root.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object).Select(item => new Candidate(
            Text(item, "trackName") ?? "", Text(item, "artistName") ?? "",
            item.TryGetProperty("duration", out var value) && value.TryGetDouble(out var duration) ? duration : 0,
            Text(item, "syncedLyrics"), Text(item, "plainLyrics"))), title, artist, seconds);
        return chosen is null ? [] : Lines(chosen.Synced, chosen.Plain);

        static string? Text(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static Line[] Pick(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return [];
        string? Text(string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        return Lines(Text("syncedLyrics"), Text("plainLyrics"));
    }

    internal static Line[] Lines(string? synced, string? plain)
    {
        if (synced is { Length: > 0 } && Parse(synced) is { Length: > 0 } lines) return lines;
        return plain is { Length: > 0 }
            ? plain.Split('\n').Select(l => new Line(-1, l.Trim())).ToArray()
            : [];
    }

    private static readonly Regex WordStamp = new(@"<(\d+):(\d+(?:[.,]\d+)?)>", RegexOptions.Compiled);

    private static double Seconds(Group minutes, Group seconds) =>
        int.Parse(minutes.Value, CultureInfo.InvariantCulture) * 60 + double.Parse(seconds.Value.Replace(',', '.'), CultureInfo.InvariantCulture);

    /// <summary>LRC text: "[01:23.45] words", a line may carry several stamps; "enhanced" lines also time each word: "&lt;01:23.45&gt;word".</summary>
    internal static Line[] Parse(string lrc)
    {
        var lines = new List<Line>();
        foreach (var raw in lrc.Split('\n'))
        {
            var stamps = Stamp.Matches(raw);
            if (stamps.Count == 0) continue;
            var body = Stamp.Replace(raw, "").Trim();
            Word[]? words = null;
            var text = body;
            if (WordStamp.IsMatch(body))
            {
                var found = new List<Word>();
                var marks = WordStamp.Matches(body);
                for (var i = 0; i < marks.Count; i++)
                {
                    var end = i + 1 < marks.Count ? marks[i + 1].Index : body.Length;
                    var piece = body[(marks[i].Index + marks[i].Length)..end];
                    if (piece.Trim().Length > 0) found.Add(new Word(Seconds(marks[i].Groups[1], marks[i].Groups[2]), piece));
                }
                text = WordStamp.Replace(body, "").Trim();
                if (found.Count > 0) words = found.ToArray();
            }
            foreach (Match stamp in stamps)
                lines.Add(new Line(Seconds(stamp.Groups[1], stamp.Groups[2]), text, words));
        }
        return lines.OrderBy(l => l.Seconds).ToArray();
    }

    /// <summary>How many words of an enhanced line have started at <paramref name="seconds"/> (0 for a line without word times).</summary>
    internal static int WordsStarted(Line line, double seconds) => line.Words is null ? 0 : line.Words.Count(word => word.Seconds <= seconds);

    /// <summary>True when the first letter of the text is from a right-to-left script (Arabic, Hebrew, Persian, Urdu).</summary>
    internal static bool IsRightToLeft(string text)
    {
        foreach (var ch in text)
        {
            if (!char.IsLetter(ch)) continue;
            return ch is (>= '\u0590' and <= '\u08FF') or (>= '\uFB1D' and <= '\uFDFF') or (>= '\uFE70' and <= '\uFEFF');
        }
        return false;
    }

    /// <summary>The line being sung at <paramref name="seconds"/>, or -1 before the first one.</summary>
    internal static int IndexAt(IReadOnlyList<Line> lines, double seconds)
    {
        var index = -1;
        for (var i = 0; i < lines.Count && lines[i].Seconds >= 0 && lines[i].Seconds <= seconds; i++) index = i;
        return index;
    }
}
