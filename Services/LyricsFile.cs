using System.Globalization;
using System.Text.Json;

namespace Dockhaven.Services;

/// <summary>
/// Reads the word times out of a "Lyricsfile" (the YAML document LRCLIB keeps for word-synced lyrics:
/// <c>lines: - text: ... start_ms: ... words: - text: ... start_ms: ...</c>). A small reader for exactly that shape, no package.
/// Anything unexpected gives an empty list, never an exception: the caller then falls back to the line-synced text.
/// </summary>
internal static class LyricsFile
{
    private const int MaximumCharacters = 1024 * 1024, MaximumLines = 5000, MaximumWords = 200;
    private const long MaximumMilliseconds = 10L * 60 * 60 * 1000;

    private sealed class Entry
    {
        public string Text = "";
        public long Start = -1;
        public List<Lyrics.Word> Words = [];
    }

    internal static Lyrics.Line[] Read(string? yaml)
    {
        if (string.IsNullOrWhiteSpace(yaml) || yaml.Length > MaximumCharacters) return [];
        try { return Parse(yaml); }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException or IndexOutOfRangeException or OverflowException)
        {
            AppLog.Write($"Lyricsfile: {ex.Message}");
            return [];
        }
    }

    private static Lyrics.Line[] Parse(string yaml)
    {
        var lines = new List<Lyrics.Line>();
        var inLines = false;
        var lineIndent = -1;
        Entry? line = null;
        (string Text, long Start)? word = null;
        var inWords = false;

        void FinishWord()
        {
            if (word is { } done && line is not null && line.Words.Count < MaximumWords && done.Start is >= 0 and <= MaximumMilliseconds && done.Text.Length > 0)
                line.Words.Add(new Lyrics.Word(done.Start / 1000d, done.Text));
            word = null;
        }
        void FinishLine()
        {
            FinishWord();
            if (line is not null && line.Start is >= 0 and <= MaximumMilliseconds && lines.Count < MaximumLines)
            {
                var text = line.Text.Length > 0 ? line.Text : string.Concat(line.Words.Select(w => w.Text)).Trim();
                lines.Add(new Lyrics.Line(line.Start / 1000d, text, line.Words.Count > 0 ? line.Words.ToArray() : null));
            }
            line = null;
            inWords = false;
        }

        foreach (var raw in yaml.Split('\n'))
        {
            var row = raw.TrimEnd('\r');
            var content = row.TrimStart(' ');
            if (content.Length == 0 || content[0] == '#') continue;
            var indent = row.Length - content.Length;
            if (!inLines)
            {
                if (indent == 0 && content.StartsWith("lines:", StringComparison.Ordinal)) inLines = true;
                continue;
            }
            if (indent == 0 && content[0] != '-') break; // the next top-level key (plain: ...)

            var isItem = content.StartsWith("- ", StringComparison.Ordinal) || content == "-";
            var body = isItem ? (content.Length > 1 ? content[2..] : "") : content;
            var forWord = false;
            if (isItem)
            {
                if (lineIndent < 0) lineIndent = indent;
                if (indent == lineIndent) { FinishLine(); line = new Entry(); }
                else if (inWords && indent > lineIndent) { FinishWord(); word = ("", -1); forWord = true; }
                else continue;
            }
            else if (inWords && indent > lineIndent + 2) forWord = true;
            else FinishWord();
            if (line is null || !TrySplit(body, out var key, out var value)) continue;

            if (forWord)
            {
                if (word is null) continue;
                if (key == "text") word = (Scalar(value), word.Value.Start);
                else if (key == "start_ms" && long.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var wordStart)) word = (word.Value.Text, wordStart);
            }
            else if (key == "words") inWords = true;
            else
            {
                inWords = false;
                if (key == "text") line.Text = Scalar(value).Trim();
                else if (key == "start_ms" && long.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var start)) line.Start = start;
            }
        }
        FinishLine();
        return lines.Count > 0 && lines.Any(l => l.Words is { Length: > 0 }) ? lines.OrderBy(l => l.Seconds).ToArray() : [];
    }

    private static bool TrySplit(string body, out string key, out string value)
    {
        key = value = "";
        var colon = body.IndexOf(':');
        while (colon >= 0 && colon + 1 < body.Length && body[colon + 1] != ' ') colon = body.IndexOf(':', colon + 1);
        if (colon <= 0) return false;
        key = body[..colon].Trim();
        value = body[(colon + 1)..];
        return key.Length > 0 && key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
    }

    /// <summary>A YAML scalar: 'single' (a doubled quote is one quote), "double" (JSON escapes) or plain text.</summary>
    private static string Scalar(string value)
    {
        value = value.Trim();
        if (value.Length >= 2 && value[0] == '\'')
        {
            var builder = new System.Text.StringBuilder();
            for (var i = 1; i < value.Length; i++)
            {
                if (value[i] == '\'')
                {
                    if (i + 1 < value.Length && value[i + 1] == '\'') { builder.Append('\''); i++; continue; }
                    break;
                }
                builder.Append(value[i]);
            }
            return builder.ToString();
        }
        if (value.Length >= 2 && value[0] == '"')
        {
            var end = value.LastIndexOf('"');
            if (end > 0)
            {
                try { return JsonSerializer.Deserialize<string>(value[..(end + 1)]) ?? ""; }
                catch (JsonException) { return value[1..end]; }
            }
        }
        var hash = value.IndexOf(" #", StringComparison.Ordinal);
        return hash >= 0 ? value[..hash].TrimEnd() : value;
    }
}
