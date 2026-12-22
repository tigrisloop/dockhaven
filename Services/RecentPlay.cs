using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace Dockhaven.Services;

/// <summary>
/// Plays a song from the "recently played" list again, as far as that is possible. Windows does not give other apps the address
/// of what a player is playing. What is known is kept with the song (<see cref="RecentSongs"/>): a browser song's video id (read
/// from the browser's list on the card's back, or found by an earlier click) and another player's file once it was found. Those
/// open straight away, without a search. Otherwise the song is found again by its title and artist, by player:
/// <list type="bullet">
/// <item>Spotify: its desktop app's search for the song (<c>spotify:search:...</c>) when the app is installed, otherwise the web player's search. This opens the search; it does not start the song (Spotify gives no play command to other apps).</item>
/// <item>A browser (YouTube, YouTube Music): the first YouTube result, which plays.</item>
/// <item>Any other player: an audio file of that name in the Music folder, opened in its default player; when there is none, nothing is opened and the person is told.</item>
/// </list>
/// The words go to a web service only when the listener clicks a song of a browser or of Spotify without its app.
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

    internal enum Kind { Spotify, Browser, Other }

    internal static bool IsSpotify(string? player) => player?.Contains("spotify", StringComparison.OrdinalIgnoreCase) == true;

    internal static Kind KindOf(string? player) => IsSpotify(player) ? Kind.Spotify : TrackTitle.IsBrowserPlayer(player) ? Kind.Browser : Kind.Other;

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

    /// <summary>Spotify's app search address for a song (pure, tested).</summary>
    internal static string SpotifySearch(string title, string artist) => "spotify:search:" + Uri.EscapeDataString(Query(title, artist));

    [GeneratedRegex("^spotify:search:[A-Za-z0-9%._~-]{1,600}$")]
    private static partial Regex SafeSpotify();

    /// <summary>
    /// The one non-web address this class opens. <see cref="ShortcutPolicy.Allowed"/> knows only web addresses and files, so this
    /// narrower check stands in for it: exactly "spotify:search:" and escaped text, nothing that can carry a command.
    /// </summary>
    internal static bool IsSafeSpotifyAddress(string address) => SafeSpotify().IsMatch(address);

    /// <summary>True when Windows has an app registered for spotify: addresses (the Spotify desktop app).</summary>
    internal static bool SpotifyAppInstalled()
    {
        try { using var key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"spotify\shell\open\command"); return key is not null; }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
    }

    /// <summary>The first video in a YouTube results page, or null (pure, tested).</summary>
    internal static string? FirstVideoId(string html) => VideoId().Match(html) is { Success: true } match ? match.Groups[1].Value : null;

    [GeneratedRegex("\"videoRenderer\":\\{\"videoId\":\"([A-Za-z0-9_-]{11})\"")]
    private static partial Regex VideoId();

    private static readonly string[] AudioExtensions = [".mp3", ".flac", ".m4a", ".wav", ".ogg", ".opus", ".wma", ".aac"];

    /// <summary>An audio file under <paramref name="root"/> whose name holds the title and whose name or folders hold the artist, or null.</summary>
    internal static string? FindLocalFile(string root, string title, string artist)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return null;
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var path in Directory.EnumerateFiles(root, "*.*", options).Take(20000))
            {
                if (!IsAudio(path)) continue;
                var folder = Path.GetDirectoryName(path) ?? "";
                var parents = Path.GetFileName(folder) + " " + Path.GetFileName(Path.GetDirectoryName(folder) ?? "");
                if (LocalLyrics.Matches(Path.GetFileNameWithoutExtension(path), parents, title, artist)) return path;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { AppLog.Write($"Recent song lookup: {ex.Message}"); }
        return null;
    }

    internal enum Step { OpenAddress, OpenFile, Nothing }

    /// <summary>
    /// What to open: an address (checked by the caller), a file, or nothing. <paramref name="Search"/>: only a search opens, the song
    /// does not start. <paramref name="Video"/> is the id a browser song's address was built from.
    /// </summary>
    internal sealed record Plan(Step Step, string? Target, bool Search = false, string? Video = null);

    private static string Watch(string id) => "https://www.youtube.com/watch?v=" + id;

    /// <summary>The click on a recent song, from the music card and the desktop widget. Keeps what it found for next time.</summary>
    internal static async void Play(RecentSongs.Song song)
    {
        try
        {
            Dockhaven.Widgets.Ui.ShowHud("IconMusic", UiText.Get("MediaOpeningSong"));
            var plan = await PlanAsync(song.Player, song.Title, song.Artist, song.Video, song.File);
            if (!MayOpen(plan))
            {
                Dockhaven.Widgets.Ui.ShowHud("IconMusic", UiText.Get("MediaSongNotFound"));
                return;
            }
            Dockhaven.Widgets.Ui.Open(plan.Target!);
            if (plan.Search) Dockhaven.Widgets.Ui.ShowHud("IconMusic", UiText.Get("MediaSearchOnly"));
            else RecentSongs.Shared.RecordSource(song.Key, plan.Video, plan.Step == Step.OpenFile ? plan.Target : null);
        }
        catch (Exception ex) { AppLog.Write($"Recent song: {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>Decides what a click on a recent song does (see the class description).</summary>
    internal static async Task<Plan> PlanAsync(string? player, string title, string artist, string? video = null, string? file = null)
    {
        switch (KindOf(player))
        {
            case Kind.Spotify:
                return SpotifyAppInstalled()
                    ? new Plan(Step.OpenAddress, SpotifySearch(title, artist), Search: true)
                    : new Plan(Step.OpenAddress, SearchUri(player, title, artist).AbsoluteUri, Search: true);
            case Kind.Browser:
                if (video is { Length: 11 } && video.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
                    return new Plan(Step.OpenAddress, Watch(video), Video: video);
                var search = SearchUri(player, title, artist);
                try
                {
                    using var response = await Http.GetAsync(search).ConfigureAwait(false);
                    if (response.IsSuccessStatusCode && FirstVideoId(await response.Content.ReadAsStringAsync().ConfigureAwait(false)) is { } id)
                        return new Plan(Step.OpenAddress, Watch(id), Video: id);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { AppLog.Write($"Recent song lookup: {ex.Message}"); }
                return new Plan(Step.OpenAddress, search.AbsoluteUri, Search: true);
            default:
                // Only an audio file: the stored path comes from a file on disk, and the shortcut policy alone would let a program run.
                var found = await Task.Run(() => file is not null && IsAudio(file) && File.Exists(file) ? file : FindLocalFile(LocalLyrics.Root, title, artist)).ConfigureAwait(false);
                return found is null ? new Plan(Step.Nothing, null) : new Plan(Step.OpenFile, found);
        }
    }

    private static bool IsAudio(string path) => AudioExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>True when the plan's target may be opened: a web address or file the shortcut policy allows, or the one Spotify address.</summary>
    internal static bool MayOpen(Plan plan) => plan.Target is { } target && plan.Step switch
    {
        Step.OpenAddress => IsSafeSpotifyAddress(target) || ShortcutPolicy.Allowed(target),
        Step.OpenFile => ShortcutPolicy.Allowed(target),
        _ => false
    };
}
