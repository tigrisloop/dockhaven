using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dockhaven.Services;

/// <summary>How a video fills a display: cover it (Fill), sit inside it (Fit), or run across all displays (Span).</summary>
internal enum WallpaperFit { Fill, Fit, Span }

/// <summary>What the playlist shows on each display: the same video, the next video on each, or one video across all.</summary>
internal enum PlaylistLayout { SameOnAll, DifferentOnEach, SpanAll }

/// <summary>
/// One video in the user's library. The library only remembers where the file is; the file itself belongs to the
/// user and is never moved, copied or deleted by Dockhaven.
/// </summary>
internal sealed class LibraryVideo
{
    public string Id { get; set; } = "";
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public double DurationSeconds { get; set; }
    public long SizeBytes { get; set; }
    public double FrameRate { get; set; }
    public bool Favorite { get; set; }
    public DateTime AddedUtc { get; set; }
    public DateTime? LastUsedUtc { get; set; }
}

/// <summary>The video and fit chosen for one display. <see cref="Label"/> is only a reminder of what the display was called.</summary>
internal sealed class DisplayChoice
{
    public string VideoId { get; set; } = "";
    public WallpaperFit Fit { get; set; }
    public string Label { get; set; } = "";

    internal DisplayChoice Copy() => new() { VideoId = VideoId, Fit = Fit, Label = Label };
}

internal sealed class WallpaperPlaylistInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> VideoIds { get; set; } = [];
    public int IntervalMinutes { get; set; } = 30;
    public bool Shuffle { get; set; }
    public PlaylistLayout Layout { get; set; }
}

/// <summary>What is saved in <c>wallpaper-library.json</c>.</summary>
internal sealed class WallpaperLibraryData
{
    public int Version { get; set; } = 1;
    public List<LibraryVideo> Videos { get; set; } = [];
    public List<WallpaperPlaylistInfo> Playlists { get; set; } = [];
    /// <summary>One choice per display, keyed by <see cref="WallpaperDisplayKey"/>. Displays that are unplugged stay here.</summary>
    public Dictionary<string, DisplayChoice> Displays { get; set; } = [];
    /// <summary>The choices as they were before the last change (for Restore previous).</summary>
    public Dictionary<string, DisplayChoice> Previous { get; set; } = [];
    /// <summary>The single file of the main display (the older setting) as it was before the last change.</summary>
    public string? PreviousMainPath { get; set; }
    public string? ActivePlaylistId { get; set; }
    public int PlaylistCursor { get; set; }
    public int PlaylistSeed { get; set; } = 1;
    public DateTime? PlaylistChangedUtc { get; set; }
}

/// <summary>
/// The wallpaper library: the videos the user imported, favorites, recently used, one choice per display and playlists.
/// All the rules live here (pure, tested); <see cref="Save"/> writes the file and <see cref="Load"/> reads it back,
/// keeping a copy of a damaged file and never saving over one that could not be read.
/// </summary>
internal sealed class WallpaperLibrary
{
    internal const int MaxRecent = 12;
    /// <summary>The file layout this build writes. A file with a higher number came from a newer Dockhaven.</summary>
    internal const int CurrentVersion = 1;
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static WallpaperLibrary? _shared;

    /// <summary>The library of this PC's Dockhaven (read once, then shared by the wallpaper and the settings page).</summary>
    internal static WallpaperLibrary Shared => _shared ??= Load(DefaultPath);
    /// <summary>Lets a test use its own library instead of the user's.</summary>
    internal static void UseForTests(WallpaperLibrary? library) => _shared = library;
    internal static string DefaultPath => System.IO.Path.Combine(App.DataDirectory, "wallpaper-library.json");
    /// <summary>Preview pictures live next to the library file (so a test library never writes into the user's folder).</summary>
    internal static string ThumbnailFolder => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Shared._file) ?? App.DataDirectory, "wallpaper-thumbs");

    private readonly string _file;
    internal WallpaperLibraryData Data { get; private set; }
    /// <summary>Set when the saved file could not be read; the old file was kept next to it.</summary>
    internal string? LoadError { get; private set; }

    internal WallpaperLibrary(string file, WallpaperLibraryData? data = null)
    {
        _file = file;
        Data = data ?? new();
    }

    internal static WallpaperLibraryData? Parse(string json) => JsonSerializer.Deserialize<WallpaperLibraryData>(json, Json);

    internal static WallpaperLibrary Load(string file)
    {
        var library = new WallpaperLibrary(file);
        if (!File.Exists(file)) return library;
        try
        {
            if (Parse(File.ReadAllText(file)) is { } data) library.Data = data;
            else UnreadableFile.Keep(file);
            if (library.Data.Version > CurrentVersion) KeepNewerFile(file, library.Data.Version);
            library.Clean();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            library.LoadError = ex.Message;
            library.Data = new();
            UnreadableFile.Keep(file, ex);
            AppLog.Write("Wallpaper library could not be read: " + ex.Message);
        }
        return library;
    }

    /// <summary>
    /// A newer Dockhaven wrote this file (an older and a newer Dockhaven can share one data folder): fields this build does not know are
    /// lost when it saves, so the file as it was is kept next to it first (the first copy stays; it is never overwritten).
    /// </summary>
    private static void KeepNewerFile(string file, int version)
    {
        AppLog.Write($"Wallpaper library: the file is version {version}, this build knows {CurrentVersion}; keeping a copy before it is saved");
        try { File.Copy(file, file + ".v" + version + ".bak", overwrite: false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Drops entries a hand-edited or older file could not make sense of, and repairs nulls and out-of-range values.</summary>
    private void Clean()
    {
        Data.Version = CurrentVersion;
        Data.Videos = (Data.Videos ?? []).Where(v => !string.IsNullOrWhiteSpace(v?.Id) && !string.IsNullOrWhiteSpace(v.Path))
            .GroupBy(v => v.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        foreach (var video in Data.Videos)
        {
            if (string.IsNullOrWhiteSpace(video.Name)) video.Name = System.IO.Path.GetFileNameWithoutExtension(video.Path) ?? "";
            video.Width = Math.Max(0, video.Width);
            video.Height = Math.Max(0, video.Height);
            video.SizeBytes = Math.Max(0, video.SizeBytes);
            video.DurationSeconds = WallpaperProbe.BoundDuration(video.DurationSeconds);
            video.FrameRate = double.IsFinite(video.FrameRate) && video.FrameRate is > 0 and <= 1000 ? video.FrameRate : 0;
        }
        Data.Playlists = (Data.Playlists ?? []).Where(p => !string.IsNullOrWhiteSpace(p?.Id)).ToList();
        foreach (var playlist in Data.Playlists)
        {
            playlist.Name ??= "";
            playlist.VideoIds = (playlist.VideoIds ?? []).Where(Has).ToList();
            if (!Enum.IsDefined(playlist.Layout)) playlist.Layout = PlaylistLayout.SameOnAll;
            playlist.IntervalMinutes = Math.Clamp(playlist.IntervalMinutes, WallpaperPlaylist.MinMinutes, WallpaperPlaylist.MaxMinutes);
        }
        Data.Displays = CleanChoices(Data.Displays);
        Data.Previous = CleanChoices(Data.Previous);
        if (Data.ActivePlaylistId is not null && Playlist(Data.ActivePlaylistId) is null) Data.ActivePlaylistId = null;
    }

    private Dictionary<string, DisplayChoice> CleanChoices(Dictionary<string, DisplayChoice>? choices)
    {
        var clean = new Dictionary<string, DisplayChoice>();
        foreach (var (key, choice) in choices ?? [])
        {
            if (string.IsNullOrWhiteSpace(key) || choice is null || !Has(choice.VideoId)) continue;
            choice.Label ??= "";
            if (!Enum.IsDefined(choice.Fit)) choice.Fit = WallpaperFit.Fill;
            clean[key] = choice;
        }
        return clean;
    }

    /// <summary>The state as text, so a change that cannot be saved can be undone.</summary>
    private string Capture() => JsonSerializer.Serialize(Data, Json);

    private void Restore(string snapshot)
    {
        Data = JsonSerializer.Deserialize<WallpaperLibraryData>(snapshot, Json) ?? new();
        Clean();
    }

    /// <summary>
    /// Applies <paramref name="change"/>, saves the library and then runs <paramref name="commitSettings"/> (null when it worked,
    /// otherwise an error text). When either step fails the library goes back to what it was, in memory and on disk, and the
    /// error is returned, so a failed save is never reported as success.
    /// </summary>
    internal string? CommitChange(Action change, Func<string?>? commitSettings = null)
    {
        var before = Capture();
        change();
        var error = Save();
        var saved = error is null;
        if (saved && commitSettings is not null) error = commitSettings();
        if (error is null) return null;
        Restore(before);
        if (saved) Save();
        return error;
    }

    /// <summary>The preview picture of a video: a leaf of this library's thumbnail folder that cannot leave it, whatever the id says.</summary>
    internal static string ThumbnailPath(string folder, string id) => System.IO.Path.Combine(folder, SafeLeaf(id) + ".thumb");

    /// <summary>
    /// A file name made from an id. Ids Dockhaven made (32 hex digits) are kept; anything else (a hand-edited file with a drive,
    /// slashes or dots in the id) is hashed, so no id can point outside the folder.
    /// </summary>
    internal static string SafeLeaf(string? id)
    {
        id ??= "";
        if (id.Length == 32 && id.All(Uri.IsHexDigit)) return id.ToLowerInvariant();
        return "h" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(id)))[..32].ToLowerInvariant();
    }

    /// <summary>Writes the file (to a temporary file first, so a crash never leaves half a library). Returns an error text or null.</summary>
    internal string? Save()
    {
        if (UnreadableFile.Holds(_file)) return LoadError ?? "Wallpaper library could not be read.";
        if (RestoredFiles.Keeps(_file)) return null;   // the restored file is what the next start reads
        try
        {
            var folder = System.IO.Path.GetDirectoryName(_file);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            var temporary = _file + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(Data, Json));
            File.Move(temporary, _file, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Wallpaper library could not be saved: " + ex.Message);
            return ex.Message;
        }
    }

    // ---- videos

    internal IReadOnlyList<LibraryVideo> Videos => Data.Videos;
    internal LibraryVideo? Video(string? id) => id is null ? null : Data.Videos.FirstOrDefault(v => v.Id == id);
    private bool Has(string? id) => id is not null && Data.Videos.Any(v => v.Id == id);

    private static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Adds a video, or returns the one already listed for the same file.</summary>
    internal LibraryVideo Add(string path, VideoFacts facts, DateTime nowUtc)
    {
        if (Data.Videos.FirstOrDefault(v => SamePath(v.Path, path)) is { } existing)
        {
            Fill(existing, facts);
            return existing;
        }
        var video = new LibraryVideo { Id = Guid.NewGuid().ToString("N"), Path = path, Name = System.IO.Path.GetFileNameWithoutExtension(path), AddedUtc = nowUtc };
        Fill(video, facts);
        Data.Videos.Add(video);
        return video;
    }

    private static void Fill(LibraryVideo video, VideoFacts facts)
    {
        video.Width = facts.Width;
        video.Height = facts.Height;
        video.DurationSeconds = facts.DurationSeconds;
        video.SizeBytes = facts.SizeBytes;
        video.FrameRate = facts.FrameRate;
    }

    /// <summary>Takes a video off the list, and off every display and playlist. The user's file is not touched.</summary>
    internal bool Remove(string id)
    {
        if (Data.Videos.RemoveAll(v => v.Id == id) == 0) return false;
        // Only a removal that changes a display's choice is an undo point; an unrelated video leaves the earlier one alone.
        if (Data.Displays.Values.Any(d => d.VideoId == id)) Snapshot();
        foreach (var key in Data.Previous.Where(d => d.Value.VideoId == id).Select(d => d.Key).ToList()) Data.Previous.Remove(key);
        foreach (var key in Data.Displays.Where(d => d.Value.VideoId == id).Select(d => d.Key).ToList()) Data.Displays.Remove(key);
        foreach (var playlist in Data.Playlists) playlist.VideoIds.RemoveAll(x => x == id);
        return true;
    }

    /// <summary>The file moved: point the entry at its new place (and refresh what is known about it).</summary>
    internal bool Locate(string id, string newPath, VideoFacts facts)
    {
        if (Video(id) is not { } video) return false;
        video.Path = newPath;
        Fill(video, facts);
        return true;
    }

    internal void SetFavorite(string id, bool favorite)
    {
        if (Video(id) is { } video) video.Favorite = favorite;
    }

    internal void MarkUsed(string id, DateTime nowUtc)
    {
        if (Video(id) is { } video) video.LastUsedUtc = nowUtc;
    }

    internal IReadOnlyList<LibraryVideo> Favorites() =>
        Data.Videos.Where(v => v.Favorite).OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    internal IReadOnlyList<LibraryVideo> Recent(int count = MaxRecent) =>
        Data.Videos.Where(v => v.LastUsedUtc is not null).OrderByDescending(v => v.LastUsedUtc).Take(count).ToList();

    /// <summary>Filters the list by name (case-insensitive) and, when asked, to favorites only. Newest first.</summary>
    internal IReadOnlyList<LibraryVideo> Search(string? text, bool favoritesOnly = false)
    {
        var term = (text ?? "").Trim();
        return Data.Videos.Where(v => (!favoritesOnly || v.Favorite)
                && (term.Length == 0 || v.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase)))
            .OrderByDescending(v => v.AddedUtc).ToList();
    }

    // ---- one choice per display

    private void Snapshot() => Data.Previous = Data.Displays.ToDictionary(d => d.Key, d => d.Value.Copy());

    /// <summary>
    /// Call before a change that may also change the main display's single file (the older setting), with the file it has now,
    /// so Restore previous can bring that file back too.
    /// </summary>
    internal void NoteMainPath(string? mainPath) => Data.PreviousMainPath = mainPath;

    /// <summary>Remembers the video and fit for one display (by its key; missing displays keep theirs).</summary>
    internal void Assign(string displayKey, string label, string videoId, WallpaperFit fit)
    {
        if (!Has(videoId)) return;
        if (Data.Displays.TryGetValue(displayKey, out var current) && current.VideoId == videoId && current.Fit == fit)
        {
            current.Label = label; // the same choice again changes nothing, so it keeps the earlier undo point
            return;
        }
        Snapshot();
        Data.Displays[displayKey] = new DisplayChoice { VideoId = videoId, Fit = fit, Label = label };
    }

    internal void Unassign(string displayKey)
    {
        if (!Data.Displays.ContainsKey(displayKey)) return;
        Snapshot();
        Data.Displays.Remove(displayKey);
    }

    internal DisplayChoice? ChoiceFor(string? displayKey) =>
        displayKey is not null && Data.Displays.TryGetValue(displayKey, out var choice) ? choice : null;

    /// <summary>
    /// Brings back the choices and the main display's single file from before the last change; <paramref name="mainPath"/> in,
    /// the file to use now out. Doing it twice undoes the undo.
    /// </summary>
    internal bool RestorePrevious(string? mainPath, out string? restoredMainPath)
    {
        restoredMainPath = mainPath;
        if (!CanRestorePrevious(mainPath)) return false;
        var now = Data.Displays;
        Data.Displays = Data.Previous.ToDictionary(d => d.Key, d => d.Value.Copy());
        Data.Previous = now;
        restoredMainPath = Data.PreviousMainPath ?? mainPath;
        Data.PreviousMainPath = mainPath;
        return true;
    }

    /// <summary>True when going back would change something (the choices or the main file now differ from the ones before).</summary>
    internal bool CanRestorePrevious(string? mainPath) =>
        !PreviousMatchesNow() || (Data.PreviousMainPath is not null && !string.Equals(Data.PreviousMainPath, mainPath ?? "", StringComparison.OrdinalIgnoreCase));
    private bool PreviousMatchesNow() => Data.Previous.Count == Data.Displays.Count
        && Data.Displays.All(d => Data.Previous.TryGetValue(d.Key, out var p) && p.VideoId == d.Value.VideoId && p.Fit == d.Value.Fit);

    // ---- playlists

    internal WallpaperPlaylistInfo? Playlist(string? id) => id is null ? null : Data.Playlists.FirstOrDefault(p => p.Id == id);

    internal WallpaperPlaylistInfo AddPlaylist(string name)
    {
        var playlist = new WallpaperPlaylistInfo { Id = Guid.NewGuid().ToString("N"), Name = name };
        Data.Playlists.Add(playlist);
        return playlist;
    }

    internal void RemovePlaylist(string id)
    {
        Data.Playlists.RemoveAll(p => p.Id == id);
        if (Data.ActivePlaylistId == id) Data.ActivePlaylistId = null;
    }

    /// <summary>Starts (or, with null, stops) a playlist. The rotation begins at its first video.</summary>
    internal void ActivatePlaylist(string? id, DateTime nowUtc)
    {
        Data.ActivePlaylistId = id is not null && Playlist(id) is not null ? id : null;
        Data.PlaylistCursor = 0;
        Data.PlaylistSeed = 1;
        Data.PlaylistChangedUtc = nowUtc;
    }

    /// <summary>The playlist's videos whose file can be played now (<paramref name="playable"/> is asked with the file's path).</summary>
    private IReadOnlyList<string> PlayableIds(WallpaperPlaylistInfo playlist, Func<string, bool> playable) =>
        WallpaperPlaylist.Playable(playlist.VideoIds, id => Video(id) is { } video && playable(video.Path));

    /// <summary>True when the active playlist's interval has passed (no file is looked at).</summary>
    internal bool RotationDeadlinePassed(DateTime nowUtc) =>
        Playlist(Data.ActivePlaylistId) is { } playlist && WallpaperPlaylist.Due(Data.PlaylistChangedUtc, nowUtc, playlist.IntervalMinutes);

    /// <summary>The file paths of the active playlist (a snapshot to check for availability off the UI thread).</summary>
    internal IReadOnlyList<string> PlaylistPaths() =>
        Playlist(Data.ActivePlaylistId) is { } playlist
            ? playlist.VideoIds.Select(id => Video(id)?.Path).OfType<string>().ToList()
            : [];

    internal bool RotationDue(DateTime nowUtc, Func<string, bool> playable)
    {
        if (Playlist(Data.ActivePlaylistId) is not { } playlist) return false;
        // The deadline first: file checks can be slow (a disconnected network share), so they only run once a change is due.
        return WallpaperPlaylist.Due(Data.PlaylistChangedUtc, nowUtc, playlist.IntervalMinutes)
            && PlayableIds(playlist, playable).Count > 1;
    }

    internal void AdvancePlaylist(DateTime nowUtc, Func<string, bool> playable)
    {
        if (Playlist(Data.ActivePlaylistId) is not { } playlist) return;
        var count = PlayableIds(playlist, playable).Count;
        (Data.PlaylistCursor, Data.PlaylistSeed) = WallpaperPlaylist.Advance(Data.PlaylistCursor, Data.PlaylistSeed, count, playlist.Shuffle);
        Data.PlaylistChangedUtc = nowUtc;
    }

    /// <summary>
    /// What each display should play now, by display key: the playlist's videos when one runs, otherwise each
    /// display's own choice. A display with no choice is simply missing from the result.
    /// </summary>
    internal IReadOnlyDictionary<string, (LibraryVideo Video, WallpaperFit Fit)> Resolve(IReadOnlyList<string> displayKeys, Func<string, bool> playable)
    {
        var result = new Dictionary<string, (LibraryVideo, WallpaperFit)>();
        if (Playlist(Data.ActivePlaylistId) is { } playlist
            && PlayableIds(playlist, playable) is { Count: > 0 } ids)
        {
            var picks = WallpaperPlaylist.Pick(ids, playlist.Shuffle, Data.PlaylistSeed, Data.PlaylistCursor, displayKeys.Count, playlist.Layout);
            for (var i = 0; i < displayKeys.Count; i++)
            {
                if (Video(picks[i]) is not { } video) continue;
                // Span only comes from the playlist's own layout; a display's own Span choice means Fill while a playlist runs.
                var own = ChoiceFor(displayKeys[i])?.Fit ?? WallpaperFit.Fill;
                var fit = playlist.Layout == PlaylistLayout.SpanAll ? WallpaperFit.Span : own == WallpaperFit.Span ? WallpaperFit.Fill : own;
                result[displayKeys[i]] = (video, fit);
            }
            return result;
        }
        foreach (var key in displayKeys)
            if (ChoiceFor(key) is { } choice && Video(choice.VideoId) is { } video && playable(video.Path))
                result[key] = (video, choice.Fit);
        return result;
    }
}
