using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dockhaven.Services;

/// <summary>
/// The songs played lately, kept on this PC for the music card and the desktop music widget: <c>recent-songs</c> inside the data
/// folder holds <c>songs.json</c> (newest first) and one small JPEG per cover. A song goes 30 days after it was last played; at most
/// 200 songs and 10 MB, the oldest first. It is never part of a settings backup, and Settings can delete it. The file is read as
/// untrusted: a broken one is dropped, and a stored video id, cover name or file path is used only when it looks like one.
/// Writes go through one background queue and happen only when something changed.
/// </summary>
internal sealed partial class RecentSongs
{
    internal const int DefaultMaximumSongs = 200;
    internal const long DefaultMaximumBytes = 10L * 1024 * 1024;
    internal static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);
    private static readonly TimeSpan BumpAfter = TimeSpan.FromHours(1);
    private const long MaximumListBytes = 1024 * 1024;
    private const int CoverPixels = 256;

    /// <summary><paramref name="At"/>: when it was last played (Unix seconds). Video and File are what plays it again directly.</summary>
    internal sealed record Song(string Title, string Artist, string Album, string Player, int Seconds, long At,
        string? Cover = null, string? Video = null, string? File = null)
    {
        internal string Key => KeyOf(Title, Artist);
    }

    private sealed record Stored(int V, Song[]? Songs);
    private sealed record Encoded(string Name, byte[] Bytes);

    private static readonly Lazy<RecentSongs> Default = new(() => new RecentSongs(Path.Combine(DataFolder.Root, "recent-songs")));
    internal static RecentSongs Shared => Default.Value;

    private readonly string _folder;
    private readonly Func<DateTimeOffset> _clock;
    private readonly int _maximumSongs;
    private readonly long _maximumBytes;
    private readonly object _gate = new(), _queueGate = new();
    private readonly Dictionary<string, ImageSource> _pictures = [];
    private ConditionalWeakTable<ImageSource, Encoded> _encoded = [];
    private List<Song>? _songs;
    private Task _queue = Task.CompletedTask;
    private int _generation;

    public RecentSongs(string folder, Func<DateTimeOffset>? clock = null, int maximumSongs = DefaultMaximumSongs, long maximumBytes = DefaultMaximumBytes)
    {
        _folder = folder;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _maximumSongs = maximumSongs;
        _maximumBytes = maximumBytes;
    }

    /// <summary>Something was written or deleted. Raised on a background thread (on the caller's for <see cref="Clear"/>).</summary>
    internal event Action? Changed;

    internal static string KeyOf(string title, string artist) => $"{title}|{artist}";

    private string ListPath => Path.Combine(_folder, "songs.json");

    [GeneratedRegex("^[0-9a-f]{32}\\.jpg$")]
    private static partial Regex CoverName();

    [GeneratedRegex("^[A-Za-z0-9_-]{11}$")]
    private static partial Regex VideoName();

    /// <summary>The songs still within their 30 days, newest first.</summary>
    internal IReadOnlyList<Song> All()
    {
        lock (_gate) return Load().Where(s => !Expired(s)).ToArray();
    }

    /// <summary>Queues <see cref="Remember"/>; call it for the song that is playing, as often as it is reported.</summary>
    internal void Record(string title, string artist, string album, string? player, double seconds, ImageSource? art) =>
        Enqueue(() => Remember(title, artist, album, player, seconds, art));

    /// <summary>Queues <see cref="Link"/>.</summary>
    internal void RecordSource(string key, string? video, string? file) => Enqueue(() => Link(key, video, file));

    /// <summary>Everything queued so far is done (tests).</summary>
    internal Task Idle { get { lock (_queueGate) return _queue; } }

    private void Enqueue(Func<bool> work)
    {
        lock (_queueGate)
        {
            var generation = Volatile.Read(ref _generation);
            _queue = _queue.ContinueWith(_ =>
            {
                try
                {
                    bool changed;
                    lock (_gate) changed = generation == _generation && work(); // cleared meanwhile: it stays cleared
                    if (changed) Changed?.Invoke();
                }
                catch (Exception ex) { AppLog.Write($"Recent songs: {ex.GetType().Name}: {ex.Message}"); }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    /// <summary>Puts the song at the top. Returns false, and writes nothing, when nothing about it changed. The art must be frozen.</summary>
    internal bool Remember(string title, string artist, string album, string? player, double seconds, ImageSource? art)
    {
        title = Cut(title);
        artist = Cut(artist);
        if (title.Length == 0 && artist.Length == 0) return false;
        lock (_gate)
        {
            var songs = Load();
            var index = songs.FindIndex(s => s.Key == KeyOf(title, artist));
            var old = index < 0 ? null : songs[index];
            var now = _clock();
            var cover = SaveCover(art) ?? old?.Cover;
            var song = new Song(title, artist,
                Cut(album) is { Length: > 0 } a ? a : old?.Album ?? "",
                Cut(player) is { Length: > 0 } p ? p : old?.Player ?? "",
                seconds > 1 && seconds < 86400 ? (int)Math.Round(seconds) : old?.Seconds ?? 0,
                index == 0 && now - DateTimeOffset.FromUnixTimeSeconds(old!.At) < BumpAfter ? old.At : now.ToUnixTimeSeconds(),
                cover, old?.Video, old?.File);
            // A live stream's length grows all the time: a new length alone is kept in memory and written with the next change.
            if (index == 0 && old!.Seconds > 0 && song with { Seconds = old.Seconds } == old)
            {
                songs[0] = song;
                return false;
            }
            if (index == 0 && song == old) return false;
            if (index >= 0) songs.RemoveAt(index);
            songs.Insert(0, song);
            Save();
            return true;
        }
    }

    /// <summary>Keeps what plays the song directly: its video in the browser, or its file on this PC.</summary>
    internal bool Link(string key, string? video, string? file)
    {
        lock (_gate)
        {
            var songs = Load();
            var index = songs.FindIndex(s => s.Key == key);
            if (index < 0) return false;
            var song = songs[index] with
            {
                Video = video is not null && VideoName().IsMatch(video) ? video : songs[index].Video,
                File = file ?? songs[index].File
            };
            if (song == songs[index]) return false;
            songs[index] = song;
            Save();
            return true;
        }
    }

    /// <summary>Deletes the list and every cover, and drops the writes still waiting.</summary>
    internal void Clear()
    {
        lock (_gate)
        {
            _generation++;
            _songs = [];
            _encoded = [];
            _pictures.Clear();
            try
            {
                if (Directory.Exists(_folder))
                    foreach (var file in Directory.GetFiles(_folder)) Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write($"Recent songs clear: {ex.Message}"); }
        }
        Changed?.Invoke();
    }

    /// <summary>The song's cover decoded small and frozen, or null. Safe on any thread.</summary>
    internal ImageSource? LoadCover(Song song, int pixels)
    {
        if (song.Cover is not { } name || !CoverName().IsMatch(name)) return null;
        lock (_gate) if (_pictures.TryGetValue(name, out var known)) return known;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = pixels;
            image.StreamSource = new MemoryStream(System.IO.File.ReadAllBytes(Path.Combine(_folder, name)));
            image.EndInit();
            image.Freeze();
            lock (_gate) _pictures[name] = image;
            return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException
            or ArgumentException or FileFormatException or System.Runtime.InteropServices.COMException) { return null; }
    }

    /// <summary>Puts the cover into a list row's square, read off the UI thread.</summary>
    internal async void ShowCover(Border square, Song song)
    {
        try
        {
            ImageSource? image = null;
            if (song.Cover is { } name) lock (_gate) _pictures.TryGetValue(name, out image); // already decoded: no blink
            image ??= await Task.Run(() => LoadCover(song, 96));
            if (image is null) return;
            square.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            square.Child = null;
        }
        catch (Exception ex) { AppLog.Write($"Recent songs cover: {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>
    /// A Latin title in a right-to-left list reads left to right, so it is cut at its end and not at its start; it stays on the
    /// cover's side.
    /// </summary>
    internal static void ReadsItsOwnWay(TextBlock text)
    {
        if (UiText.Current.FlowDirection != System.Windows.FlowDirection.RightToLeft || Lyrics.IsRightToLeft(text.Text)) return;
        text.FlowDirection = System.Windows.FlowDirection.LeftToRight;
        text.TextAlignment = System.Windows.TextAlignment.Right;
    }

    /// <summary>Adds the first rows of a long list to <paramref name="list"/> and returns what adds the next ones (see <see cref="NearEnd"/>).</summary>
    internal static Action FillInSteps(Panel list, IReadOnlyList<Song> songs, Func<Song, System.Windows.UIElement> row)
    {
        var next = 0;
        void More()
        {
            for (var end = Math.Min(next + 30, songs.Count); next < end; next++) list.Children.Add(row(songs[next]));
        }
        More();
        return More;
    }

    /// <summary>True when the list is scrolled close to the last row there is.</summary>
    internal static bool NearEnd(ScrollChangedEventArgs e) => e.ViewportHeight > 0 && e.ExtentHeight - e.VerticalOffset - e.ViewportHeight < 300;

    /// <summary>Lets the decoded covers go (the lists are closed).</summary>
    internal void ForgetPictures()
    {
        lock (_gate) _pictures.Clear();
    }

    /// <summary>Writes the art as a JPEG of at most 256 px, named by its bytes, and returns that name; null without art.</summary>
    private string? SaveCover(ImageSource? art)
    {
        if (art is not BitmapSource bitmap || bitmap.PixelWidth < 1 || bitmap.PixelHeight < 1) return null;
        try
        {
            if (!_encoded.TryGetValue(art, out var encoded))
            {
                var scale = Math.Min(1, (double)CoverPixels / Math.Max(bitmap.PixelWidth, bitmap.PixelHeight));
                var encoder = new JpegBitmapEncoder { QualityLevel = 85 };
                encoder.Frames.Add(BitmapFrame.Create(new TransformedBitmap(bitmap, new ScaleTransform(scale, scale))));
                using var memory = new MemoryStream();
                encoder.Save(memory);
                var bytes = memory.ToArray();
                encoded = new Encoded(Convert.ToHexStringLower(SHA256.HashData(bytes))[..32] + ".jpg", bytes);
                _encoded.AddOrUpdate(art, encoded);
            }
            var path = Path.Combine(_folder, encoded.Name);
            if (!System.IO.File.Exists(path))
            {
                Directory.CreateDirectory(_folder);
                System.IO.File.WriteAllBytes(path + ".tmp", encoded.Bytes);
                System.IO.File.Move(path + ".tmp", path, overwrite: true);
            }
            return encoded.Name;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException
            or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            AppLog.Write($"Recent songs cover: {ex.Message}");
            return null;
        }
    }

    private bool Expired(Song song)
    {
        var now = _clock().ToUnixTimeSeconds();
        return now - song.At > (long)Lifetime.TotalSeconds || song.At - now > 86400; // a date in the future is not a real one
    }

    private List<Song> Load()
    {
        if (_songs is not null) return _songs;
        _songs = [];
        try
        {
            var info = new FileInfo(ListPath);
            if (!info.Exists) return _songs;
            Stored? stored = null;
            if (info.Length <= MaximumListBytes)
            {
                try { stored = JsonSerializer.Deserialize<Stored>(System.IO.File.ReadAllBytes(ListPath)); }
                catch (JsonException ex) { AppLog.Write($"Recent songs: {ex.Message}"); }
            }
            if (stored is not { V: 1, Songs: { } songs })
            {
                info.Delete();
                return _songs;
            }
            foreach (var song in songs)
            {
                if (song is null || song.At is < 0 or > 253402300000 || Cut(song.Title).Length == 0 && Cut(song.Artist).Length == 0) continue;
                _songs.Add(song with
                {
                    Title = Cut(song.Title), Artist = Cut(song.Artist), Album = Cut(song.Album), Player = Cut(song.Player),
                    Cover = song.Cover is { } c && CoverName().IsMatch(c) ? c : null,
                    Video = song.Video is { } v && VideoName().IsMatch(v) ? v : null,
                    File = song.File is { Length: <= 1000 } f ? f : null
                });
            }
            // What ran out while the dock was closed leaves the disk soon, not only with the next song.
            if (_songs.Any(Expired)) Enqueue(() => { Save(); return true; });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write($"Recent songs read: {ex.Message}"); }
        return _songs;
    }

    /// <summary>Applies the 30 days and the limits, writes the list and deletes the covers no song uses. Called under the lock.</summary>
    private void Save()
    {
        var songs = Load();
        songs.RemoveAll(Expired);
        if (songs.Count > _maximumSongs) songs.RemoveRange(_maximumSongs, songs.Count - _maximumSongs);
        try
        {
            Directory.CreateDirectory(_folder);
            var sizes = new DirectoryInfo(_folder).GetFiles("*.jpg").ToDictionary(f => f.Name, f => f.Length);
            var used = new HashSet<string>();
            long total = 0;
            for (var i = 0; i < songs.Count; i++)
            {
                if (songs[i].Cover is not { } name || !used.Add(name)) continue;
                total += sizes.GetValueOrDefault(name);
                if (total <= _maximumBytes || i == 0) continue;
                used.Remove(name);
                songs.RemoveRange(i, songs.Count - i);
            }
            var temporary = ListPath + ".tmp";
            System.IO.File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(new Stored(1, [.. songs])));
            System.IO.File.Move(temporary, ListPath, overwrite: true);
            foreach (var name in sizes.Keys)
                if (!used.Contains(name))
                {
                    _pictures.Remove(name);
                    Delete(Path.Combine(_folder, name));
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write($"Recent songs write: {ex.Message}"); }
    }

    private static void Delete(string path)
    {
        try { System.IO.File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write($"Recent songs: {ex.Message}"); }
    }

    private static string Cut(string? text) => text is null ? "" : text.Length > 300 ? text[..300] : text;
}
