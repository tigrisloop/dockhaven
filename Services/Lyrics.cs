using System.Globalization;
using System.Text.RegularExpressions;

namespace Dockhaven.Services;

/// <summary>
/// Song lyrics: a .lrc file in the Music folder first (nothing leaves the PC), then the disk cache, then LRCLIB (a free community
/// library). Only the title, artist, album and length of the song that is playing go there, and only while lyrics are switched on
/// (see <see cref="LyricsEngine"/>).
/// </summary>
internal static class Lyrics
{
    /// <summary>One word of an "enhanced" LRC line and when it starts.</summary>
    internal sealed record Word(double Seconds, string Text);

    /// <summary>A line and when it is sung; Seconds is -1 for lyrics without timing. Words is set for enhanced LRC (word by word).</summary>
    internal sealed record Line(double Seconds, string Text, Word[]? Words = null);

    /// <summary>What a lookup found.</summary>
    internal enum Status { Found, Instrumental, NotFound, Unavailable }

    /// <summary>The answer of a lookup: <see cref="Status.Unavailable"/> means lyrics are off or the library could not be asked (nothing is remembered then).</summary>
    internal sealed record Result(Status Status, Line[] Lines)
    {
        internal static Result Unavailable { get; } = new(Status.Unavailable, []);
        internal static Result NotFound { get; } = new(Status.NotFound, []);
        internal static Result Instrumental { get; } = new(Status.Instrumental, []);
    }

    private static readonly Lazy<LyricsEngine> DefaultEngine = new(LyricsEngine.CreateDefault);

    /// <summary>The engine the dock uses.</summary>
    internal static LyricsEngine Engine => DefaultEngine.Value;

    /// <summary>
    /// Off until the settings say otherwise (a missing or broken settings file means off). Switching it off also cancels a lookup
    /// that is already under way, so nothing more is sent.
    /// </summary>
    public static bool Enabled
    {
        get => Engine.Enabled;
        set => Engine.Enabled = value;
    }

    private static readonly Regex Stamp = new(@"\[([0-9]{1,3}):([0-9]{1,3}(?:[.,][0-9]{1,3})?)\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>The lyrics of the song, or an empty list when there are none (or lyrics are off, or the library cannot be reached).</summary>
    public static async Task<Line[]> FindAsync(string title, string artist, string album, double seconds, string? player = null) =>
        (await LookupAsync(title, artist, album, seconds, player).ConfigureAwait(true)).Lines;

    /// <summary>Like <see cref="FindAsync"/>, with what was found (instrumental, nothing, not asked). Never throws.</summary>
    public static Task<Result> LookupAsync(string title, string artist, string album, double seconds, string? player = null) =>
        Engine.LookupAsync(title, artist, album, seconds, player);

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

    /// <summary>A library entry: the track, its artist, its length and the kinds of text it has.</summary>
    internal sealed record Candidate(string Track, string Artist, double Duration, string? Synced, string? Plain, bool Instrumental = false, bool HasWordSync = false, string? LyricsFile = null);

    /// <summary>How far a library entry's length may be from the song's before it is another recording (seconds).</summary>
    internal const double DurationTolerance = 3;

    /// <summary>
    /// The best entry for the song: the title must match and, when the player gave a length, the entry's length must be within three
    /// seconds of it (a recording of another length would drift). Then the artist, then timed text over plain, then the closest length.
    /// (Artists are often written in another script on the library, so the artist alone never rules an entry out.)
    /// </summary>
    internal static Candidate? Choose(IEnumerable<Candidate> items, string title, string artist, double seconds)
    {
        var matching = items.Where(item => SameName(item.Track, title)
            && (item.Instrumental || item.Synced is { Length: > 0 } || item.Plain is { Length: > 0 })
            && (seconds <= 1 || item.Duration <= 0 || Math.Abs(item.Duration - seconds) <= DurationTolerance)).ToList();
        if (matching.Count == 0) return null;
        return matching
            .OrderBy(item => item.Instrumental ? 1 : 0)
            .ThenBy(item => artist.Length > 0 && SameName(item.Artist, artist) ? 0 : 1)
            .ThenBy(item => item.Synced is { Length: > 0 } ? 0 : 1)
            .ThenBy(item => seconds > 1 && item.Duration > 0 ? Math.Abs(item.Duration - seconds) : 0)
            .First();
    }

    /// <summary>The title and artist to search for (see <see cref="TrackTitle.Clean"/>).</summary>
    internal static (string Title, string Artist) SearchMetadata(string title, string artist, bool fromBrowser = false) =>
        TrackTitle.Clean(title, artist, fromBrowser);

    internal static Line[] Lines(string? synced, string? plain)
    {
        if (synced is { Length: > 0 } && Parse(synced) is { Length: > 0 } lines) return lines;
        return plain is { Length: > 0 and <= MaximumTextLength }
            ? plain.Split('\n').Take(MaximumLines).Select(l => new Line(-1, l.Trim())).ToArray()
            : [];
    }

    private const int MaximumTextLength = 1024 * 1024, MaximumLines = 5000;
    private const double MaximumSeconds = 10 * 3600;

    private static readonly Regex WordStamp = new(@"<([0-9]{1,3}):([0-9]{1,3}(?:[.,][0-9]{1,3})?)>", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>A stamp's time, or false for a number that makes no sense (too large, malformed). Never throws.</summary>
    private static bool TrySeconds(Group minutes, Group seconds, out double total)
    {
        total = 0;
        if (!int.TryParse(minutes.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var whole)
            || !double.TryParse(seconds.Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rest)) return false;
        total = whole * 60 + rest;
        return double.IsFinite(total) && total is >= 0 and <= MaximumSeconds;
    }

    /// <summary>LRC text: "[01:23.45] words", a line may carry several stamps; "enhanced" lines also time each word: "&lt;01:23.45&gt;word". A bad stamp is skipped, never an error.</summary>
    internal static Line[] Parse(string? lrc)
    {
        var lines = new List<Line>();
        if (string.IsNullOrEmpty(lrc) || lrc.Length > MaximumTextLength) return [];
        foreach (var raw in lrc.Split('\n'))
        {
            if (lines.Count >= MaximumLines) break;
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
                    if (piece.Trim().Length > 0 && TrySeconds(marks[i].Groups[1], marks[i].Groups[2], out var at)) found.Add(new Word(at, piece));
                }
                text = WordStamp.Replace(body, "").Trim();
                if (found.Count > 0) words = found.ToArray();
            }
            foreach (Match stamp in stamps)
                if (TrySeconds(stamp.Groups[1], stamp.Groups[2], out var seconds)) lines.Add(new Line(seconds, text, words));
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
