using System.Net.Http;
using System.Text.RegularExpressions;

namespace Dockhaven.Services;

/// <summary>
/// Plays a song from the "recently played" list again. Windows does not give other apps the address of what a player is playing, so the
/// song is looked up by its title and artist on the service it came from: Spotify's web player, otherwise YouTube, where the first
/// result is opened to play. The words go to that service only when the listener clicks the song.
/// </summary>
internal static partial class RecentPlay
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(6), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Dockhaven");
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
        return client;
    }

    internal static bool IsSpotify(string? player) => player?.Contains("spotify", StringComparison.OrdinalIgnoreCase) == true;

    internal static string Query(string title, string artist) =>
        string.IsNullOrWhiteSpace(artist) ? title.Trim() : $"{title.Trim()} {artist.Trim()}";

    /// <summary>The page to open for a song: the service's own search (pure, tested).</summary>
    internal static Uri SearchUri(string? player, string title, string artist)
    {
        var query = Uri.EscapeDataString(Query(title, artist));
        return IsSpotify(player)
            ? new Uri("https://open.spotify.com/search/" + query)
            : new Uri("https://www.youtube.com/results?search_query=" + query);
    }

    /// <summary>The first video in a YouTube results page, or null (pure, tested).</summary>
    internal static string? FirstVideoId(string html) => VideoId().Match(html) is { Success: true } match ? match.Groups[1].Value : null;

    [GeneratedRegex("\"videoRenderer\":\\{\"videoId\":\"([A-Za-z0-9_-]{11})\"")]
    private static partial Regex VideoId();

    /// <summary>The address to open: the song itself when it can be found, otherwise the search page.</summary>
    internal static async Task<Uri> ResolveAsync(string? player, string title, string artist)
    {
        var search = SearchUri(player, title, artist);
        if (IsSpotify(player)) return search;
        try
        {
            using var response = await Http.GetAsync(search);
            if (response.IsSuccessStatusCode && FirstVideoId(await response.Content.ReadAsStringAsync()) is { } id)
                return new Uri("https://www.youtube.com/watch?v=" + id);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { AppLog.Write($"Recent song lookup: {ex.Message}"); }
        return search;
    }
}
