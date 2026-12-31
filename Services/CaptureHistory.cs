using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;
using Windows.Media.Ocr;
using Windows.System.UserProfile;

namespace Dockhaven.Services;

/// <summary>
/// Screenshot history: a copy of each capture the person saved, copied or pinned in Capture Studio, with the text Windows reads in
/// it. Pictures of a person's screen are private: they stay in one folder of the data folder, are never in a backup, a log or a
/// report, are capped in number and size, and one click deletes them. Off: nothing is read, written or started.
/// </summary>
/// <param name="read">The text of a picture; null when Windows has no language to read with. Runs on the history's own thread.</param>
internal sealed class CaptureHistory(Func<string> folder, Func<bool> on, Func<BitmapSource, string?> read, Func<DateTime> now,
    int maxCount = CaptureHistory.MaxCount, long maxBytes = CaptureHistory.MaxBytes)
{
    internal const int MaxCount = 100;
    internal const long MaxBytes = 200L * 1024 * 1024;
    private const int MaxText = 50_000;
    private const int Overlap = 200; // more than a line of text is high

    /// <summary><paramref name="Id"/> is the picture's file name. <paramref name="Text"/> is null until it has been read.</summary>
    internal sealed record Entry(string Id, DateTime Taken, string? Text);

    internal static CaptureHistory Shared { get; } = new(
        () => Path.Combine(DataFolder.Root, "capture-history"),
        () => (Application.Current as App)?.FeaturePreferences.Current.CaptureHistory?.Enabled == true,
        ReadWithWindows, () => DateTime.Now);

    // Only a name of this shape is opened or deleted: the index is a file, and a file can say anything.
    private static readonly Regex Name = new(@"^\d{8}-\d{9}-[0-9a-f]{32}\.png\z");

    private readonly object _gate = new();
    private readonly List<(string Id, DateTime Taken, BitmapSource Picture)> _waiting = [];
    private readonly HashSet<string> _tried = []; // read once per run, also when nothing came of it
    private readonly HashSet<string> _doomed = []; // removed, but Windows would not delete them yet; also in delete.txt
    private List<Entry>? _entries;                // newest last; null until first needed
    private Thread? _worker;

    internal bool On => on();

    private string Index => Path.Combine(folder(), "index.json");

    internal string PathOf(string id) => Path.Combine(folder(), id);

    /// <summary>
    /// Takes a picture that just left the editor and returns its id; null while off. <paramref name="previous"/> is what was kept of
    /// the same capture before: it goes at once, so that no version without a later blur stays behind. Writing and reading happen on
    /// a thread of their own.
    /// </summary>
    internal string? Keep(BitmapSource picture, string? previous)
    {
        if (previous is not null) Remove(previous);
        if (!on()) return null;
        if (!picture.IsFrozen)
        {
            picture = picture.Clone();
            picture.Freeze();
        }
        var taken = now();
        var id = taken.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N") + ".png";
        lock (_gate)
        {
            _waiting.Add((id, taken, picture));
            if (_worker is null)
            {
                // Lowest priority, and a background thread: it never holds up the person's work or the end of Dockhaven.
                _worker = new Thread(Work) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "Dockhaven screenshot history" };
                _worker.Start();
            }
        }
        return id;
    }

    /// <summary>Waits until all that was handed over is written and read.</summary>
    internal void Wait()
    {
        Thread? worker;
        lock (_gate) worker = _worker;
        worker?.Join();
    }

    /// <summary>The captures whose text has every word, newest first. Empty while off.</summary>
    internal IReadOnlyList<Entry> Find(string query)
    {
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || !on()) return [];
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        lock (_gate)
            return Load() is not { } entries ? [] :
            [
                .. entries.Where(e => e.Text is { } text && words.All(word => compare.IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0))
                    .OrderByDescending(e => e.Taken)
            ];
    }

    /// <summary>
    /// Tries again to delete what Windows would not delete before: after the worker's work, and when Dockhaven starts, on or off.
    /// Without such a picture it only looks whether their list is there.
    /// </summary>
    internal void Retry()
    {
        lock (_gate)
        {
            ReadDoomed();
            if (_doomed.Count > 0 && _doomed.RemoveWhere(id => Delete(PathOf(id))) > 0) StoreDoomed();
        }
    }

    internal void Remove(string id)
    {
        if (!Name.IsMatch(id)) return;
        lock (_gate)
        {
            _waiting.RemoveAll(w => w.Id == id);
            if (!Delete(PathOf(id)))
            {
                ReadDoomed();
                _doomed.Add(id);
                StoreDoomed();
            }
            if (Load()?.RemoveAll(e => e.Id == id) > 0) Store();
        }
    }

    /// <summary>Deletes the pictures and their text, on or off. False when a file could not be deleted.</summary>
    internal bool Clear()
    {
        lock (_gate)
        {
            _waiting.Clear();
            _entries = [];
            _doomed.Clear();
            try
            {
                if (!Directory.Exists(folder())) return true;
                var all = true;
                foreach (var file in Directory.GetFiles(folder()))
                {
                    var name = Path.GetFileName(file);
                    if (Name.IsMatch(name) || name.StartsWith("index.json", StringComparison.Ordinal) || name.EndsWith(".tmp", StringComparison.Ordinal))
                    {
                        if (Delete(file)) continue;
                        all = false;
                        if (Name.IsMatch(name)) _doomed.Add(name);
                    }
                }
                StoreDoomed();
                return all;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    private static bool Delete(string file)
    {
        try
        {
            File.Delete(file);
            return true;
        }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // ---- the files; call these under the gate ----

    private string Doomed => Path.Combine(folder(), "delete.txt");

    private void ReadDoomed()
    {
        try
        {
            if (File.Exists(Doomed)) _doomed.UnionWith(File.ReadAllLines(Doomed).Where(line => Name.IsMatch(line)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Trace.TraceWarning("Screenshot history: {0}", ex.GetType().Name); }
    }

    private void StoreDoomed()
    {
        try
        {
            if (_doomed.Count > 0) Write(Doomed, System.Text.Encoding.ASCII.GetBytes(string.Join('\n', _doomed)));
            else File.Delete(Doomed);
        }
        catch (DirectoryNotFoundException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Trace.TraceWarning("Screenshot history: {0}", ex.GetType().Name); }
    }

    /// <summary>Null when the file cannot be read just now: it is then left as it is.</summary>
    private List<Entry>? Load()
    {
        if (_entries is not null) return _entries;
        ReadDoomed();
        try
        {
            if (!File.Exists(Index)) return _entries = [];
            return _entries = [.. (JsonSerializer.Deserialize<Entry?[]>(File.ReadAllBytes(Index)) ?? [])
                .OfType<Entry>().Where(e => e.Id is not null && Name.IsMatch(e.Id) && !_doomed.Contains(e.Id) && File.Exists(PathOf(e.Id)))];
        }
        catch (JsonException)
        {
            try { File.Move(Index, Index + ".damaged", overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
            return _entries = [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private void Store()
    {
        try { Write(Index, JsonSerializer.SerializeToUtf8Bytes(_entries)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Trace.TraceWarning("Screenshot history: {0}", ex.GetType().Name); }
    }

    private static void Write(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path + ".tmp", bytes);
        File.Move(path + ".tmp", path, overwrite: true);
    }

    /// <summary>Removes the oldest pictures past the caps. Counted on disk, so ones a damaged index no longer names count too.</summary>
    private void Prune(List<Entry> entries)
    {
        var files = new DirectoryInfo(folder()).GetFiles("*.png").Where(f => Name.IsMatch(f.Name)).OrderByDescending(f => f.Name, StringComparer.Ordinal);
        int count = 0;
        long bytes = 0;
        foreach (var file in files)
        {
            count++;
            bytes += file.Length;
            if (count <= maxCount && bytes <= maxBytes || !Delete(file.FullName)) continue;
            entries.RemoveAll(e => e.Id == file.Name);
        }
    }

    // ---- the worker ----

    private void Work()
    {
        while (true)
        {
            (string Id, DateTime Taken, BitmapSource Picture) next = default;
            string? unread = null;
            lock (_gate)
            {
                if (_waiting.Count > 0) next = _waiting[0];
                else unread = on() ? Load()?.LastOrDefault(e => e.Text is null && !_tried.Contains(e.Id))?.Id : null;
                if (next.Id is null && unread is null)
                {
                    Retry();
                    _worker = null;
                    return;
                }
            }
            // An error must not end Dockhaven, which an unhandled one on a thread would. Only its kind is written: a message can
            // name a file.
            try
            {
                if (next.Id is not null) Add(next.Id, next.Taken, next.Picture!);
                else Read(unread!);
            }
            catch (Exception ex) { AppLog.Write("Screenshot history: " + ex.GetType().Name); }
            finally
            {
                lock (_gate)
                {
                    if (next.Id is not null) _waiting.RemoveAll(w => w.Id == next.Id);
                    else _tried.Add(unread!);
                }
            }
        }
    }

    private void Add(string id, DateTime taken, BitmapSource picture)
    {
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(picture));
        using var bytes = new MemoryStream();
        png.Save(bytes);
        lock (_gate)
        {
            // Switched off, cleared or replaced while it waited: it must not be written.
            if (!on() || !_waiting.Exists(w => w.Id == id) || Load() is not { } entries) return;
            Write(PathOf(id), bytes.ToArray());
            entries.Add(new Entry(id, taken, null));
            Prune(entries);
            Store();
        }
    }

    private void Read(string id)
    {
        BitmapSource picture;
        // Shared for delete: a removal or Clear while the file is being read must not fail.
        using (var bytes = new FileStream(PathOf(id), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            picture = BitmapFrame.Create(bytes, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            picture.Freeze();
        }
        if (read(picture) is not { } text) return;
        if (text.Length > MaxText) text = text[..MaxText];
        lock (_gate)
        {
            // Gone while it was being read: nothing of it is kept.
            var at = Load()?.FindIndex(e => e.Id == id) ?? -1;
            if (at < 0) return;
            _entries![at] = _entries[at] with { Text = text };
            Store();
        }
    }

    // ---- reading the text ----

    /// <summary>Windows reads one language at a time and shrinks a large picture, so each language reads the picture in pieces.</summary>
    private static string? ReadWithWindows(BitmapSource picture)
    {
        var available = OcrEngine.AvailableRecognizerLanguages;
        var tags = Languages(available.Select(l => l.LanguageTag).ToArray(), UiText.ContentLanguage.IetfLanguageTag, GlobalizationPreferences.Languages.ToArray());
        if (tags.Count == 0) return null;
        var lines = new HashSet<string>(StringComparer.Ordinal); // the overlaps and the languages read many lines twice
        var length = 0;
        foreach (var piece in Pieces(picture.PixelWidth, picture.PixelHeight, (int)OcrEngine.MaxImageDimension))
        {
            var part = ScreenCapture.Own(picture, piece);
            foreach (var tag in tags)
                foreach (var line in ClipboardOcr.Read(part, available.First(l => l.LanguageTag == tag)).GetAwaiter().GetResult()
                             .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    if (length < MaxText && lines.Add(line)) length += line.Length + 1;
        }
        return string.Join("\n", lines);
    }

    /// <summary>The recognizers to use: the interface language, the person's languages and English, three at most.</summary>
    internal static IReadOnlyList<string> Languages(IReadOnlyList<string> available, string interfaceTag, IReadOnlyList<string> user)
    {
        static string Base(string tag) => tag.Split('-')[0].ToLowerInvariant();
        var chosen = new[] { interfaceTag }.Concat(user).Append("en")
            .Select(wanted => available.FirstOrDefault(a => Base(a) == Base(wanted)))
            .OfType<string>().Distinct().Take(3).ToList();
        return chosen.Count > 0 ? chosen : [.. available.Take(1)];
    }

    /// <summary>The picture cut into pieces of at most <paramref name="most"/> pixels each way, neighbours overlapping.</summary>
    internal static IEnumerable<Int32Rect> Pieces(int width, int height, int most)
    {
        var overlap = Math.Min(Overlap, most / 4);
        IEnumerable<(int At, int Length)> Along(int length)
        {
            for (var at = 0; ; at += most - overlap)
            {
                yield return (at, Math.Min(most, length - at));
                if (at + most >= length) yield break;
            }
        }
        foreach (var (y, high) in Along(height))
            foreach (var (x, wide) in Along(width))
                yield return new Int32Rect(x, y, wide, high);
    }

    // ---- what is never kept ----

    /// <summary>
    /// Whether a window of an excluded program (<paramref name="excluded"/>: the clipboard widget's list of EXE names) is anywhere
    /// in the captured area, also under another window: a capture refused once too often is better than a password kept. A window
    /// whose program cannot be named counts as excluded while the list has any name. So does, while it has one, a window that
    /// <paramref name="unkept"/> says shows a capture that may not be kept (a pin or an editor): its program may be closed by now.
    /// </summary>
    internal static bool Shows(Int32Rect area, IEnumerable<ScreenCapture.VisibleWindow> windows, string excluded, Func<uint, string?> name,
        Func<nint, bool>? unkept = null)
    {
        var names = excluded.Split([',', '،'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(n => Path.GetFileNameWithoutExtension(n)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return names.Count > 0 && windows.Any(w => ScreenCapture.OnMonitor(w.Bounds, area, minimum: 1) is not null
            && (unkept?.Invoke(w.Handle) == true || name(w.Process) is not { } program || names.Contains(program)));
    }

    /// <summary>The program name of a process, null when Windows will not say.</summary>
    internal static string? ProgramName(uint process)
    {
        try
        {
            using var found = Process.GetProcessById((int)process);
            return found.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }
}

/// <summary>A capture of screenshot history: <paramref name="Line"/> is the line of its text that matched.</summary>
internal sealed record CaptureResult(string Path, string Line, DateTime Taken) : QuickResult("capture:" + Path, Line);

/// <summary>The captures whose text has the typed words: the newest three, under what else was found.</summary>
internal sealed class CaptureHistorySource(CaptureHistory history) : IQuickSource
{
    internal const int Max = 3;

    public bool Files => true;

    /// <summary>The source while screenshot history is on, else nothing to ask.</summary>
    internal static IEnumerable<IQuickSource> When(CaptureHistory history) => history.On ? [new CaptureHistorySource(history)] : [];

    public IReadOnlyList<QuickResult> Find(string query, CancellationToken cancel) => query.Length < 2 ? [] :
        [.. history.Find(query).Take(Max).Select(e => new CaptureResult(history.PathOf(e.Id), Line(e.Text!, query), e.Taken))];

    private static string Line(string text, string query)
    {
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        var first = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0];
        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var line = lines.FirstOrDefault(l => compare.IndexOf(l, first, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0) ?? lines.FirstOrDefault() ?? "";
        return line.Length > 90 ? line[..90] + "…" : line;
    }
}
