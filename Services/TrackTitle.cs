using System.Text;
using System.Text.RegularExpressions;

namespace Dockhaven.Services;

/// <summary>
/// Makes the title and artist a player reports fit a lyrics search: a YouTube title such as
/// "Artist - Song (Official Video) [4K] | Channel" becomes the song and the artist. Pure; the same input always gives the same answer.
/// Arabic and other scripts are kept as they are (only spaces and invisible direction marks are removed): this text is sent to
/// the search, so it is never run through <see cref="Lyrics.Normalize"/>, which is for comparing only.
/// </summary>
internal static partial class TrackTitle
{
    private const int MaximumLength = 200;

    // Whole bracket contents made only of these words are packaging, not part of the song: (Official Music Video), [4K], (Lyrics), (Audio).
    private const string NoiseWords = "official|new|full|hd|hq|4k|8k|uhd|1080p|720p|music|lyric|lyrics|audio|video|visuali[sz]er|animated|clip|mv|m/v|version|remaster|remastered|oficial|letra";

    [GeneratedRegex(@"\s*(?:\(([^()]*)\)|\[([^\[\]]*)\]|\{([^{}]*)\}|【([^【】]*)】|（([^（）]*)）)", RegexOptions.CultureInvariant)]
    private static partial Regex Brackets();

    [GeneratedRegex(@"^(?:" + NoiseWords + @"|\d{4}|\s|[-–—/&+.,:])+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OnlyNoise();

    [GeneratedRegex(@"^\s*(?:feat\.?|ft\.?|featuring)(?=[\s.]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FeatureStart();

    [GeneratedRegex(@"\s+(?:feat\.?|ft\.?|featuring)(?=[\s.]|$).*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FeatureTail();

    [GeneratedRegex(@"(?:\s*[-–—:]\s*(?:official\s+)?(?:(?:music|lyric|lyrics|hd|4k)\s+)*(?:video|audio|visuali[sz]er|lyrics?)|\s+(?:official\s+(?:(?:music|lyric)\s+)?(?:video|audio|visuali[sz]er)|(?:music|lyric|lyrics)\s+video|lyrics?|visuali[sz]er))\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrailingNoise();

    [GeneratedRegex(@"\s+[-–—―]\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Dash();

    [GeneratedRegex(@"^(?:remaster|live|remix|mono|stereo|version|edit|acoustic|demo|bonus|radio|single|instrumental|extended|\d{4}|feat|ft)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionSuffix();

    [GeneratedRegex(@"\s+-\s*Topic$|\s*[-–—]\s*Topic$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TopicSuffix();

    [GeneratedRegex(@"(?:vevo|official|records|recordings|channel|topic|music)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ChannelEnding();

    [GeneratedRegex(@"[^\p{L}\p{M}\p{N}]", RegexOptions.CultureInvariant)]
    private static partial Regex NotLetters();

    /// <summary>True for players that show a web video (the artist is then the uploader's channel).</summary>
    internal static bool IsBrowserPlayer(string? player) => player is { Length: > 0 } &&
        new[] { "chrome", "msedge", "edge", "brave", "vivaldi", "opera", "firefox", "yandex", "arc", "youtube" }.Any(name => player.Contains(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The song title and artist to search for. <paramref name="fromBrowser"/>: the player is a browser, so the artist is a channel.</summary>
    internal static (string Title, string Artist) Clean(string? title, string? artist, bool fromBrowser = false)
    {
        var rawTitle = Tidy(title);
        var rawArtist = Tidy(artist);
        var channelLike = rawArtist.Length == 0 || fromBrowser || LooksLikeChannel(rawArtist);
        var cleanArtist = StripFeature(TopicSuffix().Replace(rawArtist, "").Trim());

        var text = rawTitle;
        var bar = text.IndexOf(" | ", StringComparison.Ordinal);
        if (bar > 0) text = text[..bar];
        text = StripNoise(text);

        var split = Dash().Split(text, 2);
        if (split.Length == 2 && split[0].Trim().Length > 0 && split[1].Trim().Length > 0 && !VersionSuffix().IsMatch(split[1].Trim())
            && (channelLike || MatchesArtist(split[0], rawArtist)))
        {
            text = split[1];
            cleanArtist = StripFeature(StripNoise(split[0]));
        }
        var result = Limit(Unquote(StripFeature(StripNoise(text))));
        return (result.Length > 0 ? result : Limit(rawTitle), Limit(cleanArtist));
    }

    /// <summary>Spaces collapsed, invisible direction marks (RTL, LTR, embeddings, isolates, the Arabic letter mark) and zero-width characters removed.</summary>
    internal static string Tidy(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var builder = new StringBuilder(text.Length);
        var space = false;
        foreach (var ch in text)
        {
            if (ch is '\u200E' or '\u200F' or '\u061C' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\u200B' or '\u200C' or '\u200D' or '\uFEFF') continue;
            if (char.IsWhiteSpace(ch)) { space = builder.Length > 0; continue; }
            if (space) builder.Append(' ');
            space = false;
            builder.Append(ch);
        }
        return builder.ToString();
    }

    private static string Limit(string text) => text.Length <= MaximumLength ? text : text[..MaximumLength].TrimEnd();

    private static string Unquote(string text)
    {
        text = text.Trim();
        if (text.Length >= 2 && ((text[0] == '"' && text[^1] == '"') || (text[0] == '\u201C' && text[^1] == '\u201D') || (text[0] == '\u2018' && text[^1] == '\u2019') || (text[0] == '\'' && text[^1] == '\'') || (text[0] == '\u00AB' && text[^1] == '\u00BB')))
            return text[1..^1].Trim();
        return text;
    }

    /// <summary>Removes packaging in brackets and at the end of a title, then spaces left over.</summary>
    private static string StripNoise(string text)
    {
        for (var pass = 0; pass < 6; pass++)
        {
            var before = text;
            text = Brackets().Replace(text, match =>
            {
                var inside = string.Concat(match.Groups.Cast<Group>().Skip(1).Where(g => g.Success).Select(g => g.Value)).Trim();
                if (inside.Length == 0) return "";
                if (FeatureStart().IsMatch(inside)) return "";
                return OnlyNoise().IsMatch(inside) && Regex.IsMatch(inside, "[A-Za-z]") ? "" : match.Value;
            });
            text = TrailingNoise().Replace(text.Trim(), "");
            if (text == before) break;
        }
        return text.Trim().TrimEnd('-', '–', '—', '|', ':').Trim();
    }

    private static string StripFeature(string text) => FeatureTail().Replace(text, "").Trim();

    private static bool LooksLikeChannel(string artist) =>
        artist.StartsWith('@') || TopicSuffix().IsMatch(artist) || ChannelEnding().IsMatch(NotLetters().Replace(artist, ""));

    /// <summary>The name before the dash is the artist: the same name, or the channel's handle written without spaces ("TheWeekndVEVO").</summary>
    private static bool MatchesArtist(string titleArtist, string channel)
    {
        if (channel.Length == 0) return true;
        if (channel.Equals(titleArtist, StringComparison.OrdinalIgnoreCase)) return true;
        var name = NotLetters().Replace(titleArtist, "").ToUpperInvariant();
        var handle = NotLetters().Replace(channel, "").ToUpperInvariant();
        return name.Length > 0 && (handle == name || handle == name + "VEVO" || handle == name + "OFFICIAL" || handle == name + "OFFICIALCHANNEL" || handle == name + "TOPIC");
    }
}
