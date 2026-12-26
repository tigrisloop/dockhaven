using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Dockhaven.Models;
using Dockhaven.Widgets;

namespace Dockhaven.Services;

/// <summary>
/// Files by name and by content from the Windows Search index (OLE DB provider Search.CollatorDSO, table SystemIndex).
/// Nothing is copied or stored: the index is asked while the person types. One of these lives as long as one Quick Search window:
/// its COM objects stay on its own background thread, which starts with the first question and ends when it is disposed.
/// What is typed and the names that come back are private: they never go into a log.
/// </summary>
internal sealed class WindowsSearchIndex : IDisposable
{
    private const int MaxTyped = 256, MaxWords = 8, MaxWord = 64;
    // The provider fails on a very long query (measured: 30 excluded folders answer, 100 do not). The rest are filtered after.
    private const int MaxExcludedInQuery = 30, MaxExcludedText = 3000;

    private readonly Func<IIndexConnection> _open;
    private readonly BlockingCollection<Action> _jobs = [];
    private readonly object _gate = new();
    private Thread? _thread;
    private IIndexConnection? _connection;     // the index thread's own
    private bool _logged;                      // one line per window, not one per key
    private (string Typed, CancellationToken Cancel, Task<IReadOnlyList<string>?> Names, Task<IReadOnlyList<string>?> Contents)? _last;

    internal WindowsSearchIndex(Func<IIndexConnection>? open = null) => _open = open ?? (() => new SearchConnection());

    /// <summary>Windows' own Indexing Options, by the documented name of that Control Panel item: what is indexed is set there.</summary>
    internal static void OpenSettings()
    {
        var control = Path.Combine(Environment.SystemDirectory, "control.exe");
        if (!ShortcutPolicy.Allowed(control)) return;
        try { Process.Start(new ProcessStartInfo(control, "/name Microsoft.IndexingOptions") { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception ex) { AppLog.Write("Indexing Options did not open: " + ex.Message); }
    }

    /// <summary>Opens the connection ahead of the first key.</summary>
    internal void Warm() => Queue(() => Guarded(() => { }));

    /// <summary>
    /// Asks for names, then for contents (the two sources of one text get the same two answers). An answer is the paths found,
    /// or null when the index did not answer at all. <paramref name="cancel"/> drops a question that has not run yet and stops
    /// one that runs at its next row.
    /// </summary>
    internal (Task<IReadOnlyList<string>?> Names, Task<IReadOnlyList<string>?> Contents) Ask(string typed, IReadOnlyList<string> excluded, CancellationToken cancel)
    {
        lock (_gate)
        {
            if (_last is not { } last || last.Typed != typed || last.Cancel != cancel)
                _last = last = (typed, cancel, Run(NameQuery(typed, excluded), cancel), Run(ContentQuery(typed, excluded), cancel));
            return (last.Names, last.Contents);
        }
    }

    private Task<IReadOnlyList<string>?> Run(string? query, CancellationToken cancel)
    {
        var answer = new TaskCompletionSource<IReadOnlyList<string>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (query is null || !Queue(() => answer.SetResult(Read(query, cancel)))) answer.SetResult([]);
        return answer.Task;
    }

    private IReadOnlyList<string>? Read(string query, CancellationToken cancel)
    {
        var paths = new List<string>();
        if (cancel.IsCancellationRequested) return paths;
        var answered = Guarded(() =>
        {
            foreach (var url in _connection!.Read(query))
            {
                if (cancel.IsCancellationRequested) break;
                if (PathOf(url) is { } path) paths.Add(path);
            }
        });
        return answered ? paths : null;
    }

    /// <summary>Runs with an open connection. False when the index could not be opened or asked; the next question tries again.</summary>
    private bool Guarded(Action use)
    {
        try
        {
            _connection ??= _open();
            use();
            return true;
        }
        // COM reports a service that is off, a missing provider and a timeout in many ways; none may take the dock down.
        catch (Exception ex)
        {
            if (!_logged) AppLog.Write($"Windows Search did not answer: {ex.GetType().Name} 0x{ex.HResult:X8}");
            _logged = true;
            Close();
            return false;
        }
    }

    /// <summary>An item URL of the index ("file:C:/folder/name") as a path; null for what is not a file (mail, a web page).</summary>
    private static string? PathOf(string url) =>
        url.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && url[5..].Replace('/', '\\') is var path && Path.IsPathFullyQualified(path) ? path : null;

    private bool Queue(Action job)
    {
        lock (_gate)
        {
            if (_jobs.IsAddingCompleted) return false;
            _jobs.Add(job);
            if (_thread is null) (_thread = new Thread(Work) { IsBackground = true, Name = "Windows Search" }).Start();
            return true;
        }
    }

    private void Work()
    {
        foreach (var job in _jobs.GetConsumingEnumerable()) job();
        Close();
    }

    private void Close()
    {
        try { _connection?.Dispose(); }
        // On the index thread an exception would end the dock; a connection that cannot close is dropped.
        catch (Exception ex) { AppLog.Write("Windows Search did not close: " + ex.GetType().Name); }
        _connection = null;
    }

    /// <summary>Returns at once: the thread answers what is queued (cancelled questions are not run), closes and ends.</summary>
    public void Dispose()
    {
        lock (_gate) _jobs.CompleteAdding();
    }

    /// <summary>The provider takes no parameters: every value of a query goes through here.</summary>
    internal static string Literal(string value) => "'" + new string([.. value.Where(c => !char.IsControl(c))]).Replace("'", "''") + "'";

    /// <summary>The typed text as the condition of CONTAINS: each word as a prefix, all of them needed. Null: nothing to search for.</summary>
    internal static string? Condition(string typed) =>
        Words(typed) is { } words ? Literal(string.Join(" AND ", words.Select(w => "\"" + w + "*\""))) : null;

    /// <summary>
    /// The words of the typed text, for every search language it is put into. Only letters, digits, their marks and an
    /// apostrophe inside a word get through, so no quote, bracket, wildcard or operator of such a language can.
    /// Null when there is too little to search for (no word of two letters or digits).
    /// </summary>
    internal static IReadOnlyList<string>? Words(string typed)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        foreach (var rune in typed.EnumerateRunes().Take(MaxTyped).Append(new Rune(' ')))
        {
            var letter = Rune.IsLetterOrDigit(rune);
            if (letter || word.Length > 0 && (rune.Value == '\'' || Rune.GetUnicodeCategory(rune)
                    is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark))
            {
                if (word.Length + rune.Utf16SequenceLength > MaxWord) continue;
                word.Append(rune.ToString());
            }
            else if (word.Length > 0)
            {
                words.Add(word.ToString().TrimEnd('\''));
                word.Clear();
                if (words.Count == MaxWords) break;
            }
        }
        return words.Any(w => w.EnumerateRunes().Count(Rune.IsLetterOrDigit) >= 2) ? words : null;
    }

    /// <summary>The newest files whose name has these words. Null: nothing to search for.</summary>
    internal static string? NameQuery(string typed, IReadOnlyList<string> excluded) => Query(typed, excluded, 50, "System.FileName");

    /// <summary>The newest files with these words in their text. Null: nothing to search for.</summary>
    internal static string? ContentQuery(string typed, IReadOnlyList<string> excluded) => Query(typed, excluded, 16, "System.Search.Contents");

    private static string? Query(string typed, IReadOnlyList<string> excluded, int top, string column)
    {
        if (Condition(typed) is not { } words) return null;
        var without = new StringBuilder();
        foreach (var folder in excluded.Take(MaxExcludedInQuery))
        {
            var clause = " AND NOT SCOPE=" + Literal("file:" + folder.Replace('\\', '/'));
            if (without.Length + clause.Length <= MaxExcludedText) without.Append(clause);
        }
        return $"SELECT TOP {top} System.ItemUrl FROM SystemIndex WHERE SCOPE='file:'{without} AND CONTAINS({column},{words}) ORDER BY System.DateModified DESC";
    }
}

/// <summary>An open connection to the index. Every call is made on the thread that opened it.</summary>
internal interface IIndexConnection : IDisposable
{
    /// <summary>The first column of each row, one at a time.</summary>
    IEnumerable<string> Read(string query);
}

/// <summary>The Windows index through ADODB: COM, so no new package.</summary>
internal sealed class SearchConnection : IIndexConnection
{
    private readonly dynamic _connection;

    internal SearchConnection()
    {
        var type = Type.GetTypeFromProgID("ADODB.Connection") ?? throw new COMException("ADODB is not available.");
        _connection = Activator.CreateInstance(type)!;
        _connection.CommandTimeout = 5;
        _connection.Open("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
    }

    public IEnumerable<string> Read(string query)
    {
        dynamic rows = _connection.Execute(query);
        try
        {
            while (!(bool)rows.EOF)
            {
                if (rows.Fields.Item(0).Value is string value) yield return value;
                rows.MoveNext();
            }
        }
        finally
        {
            rows.Close();
            Marshal.ReleaseComObject((object)rows);
        }
    }

    public void Dispose()
    {
        try { _connection.Close(); }
        finally { Marshal.FinalReleaseComObject((object)_connection); }
    }
}

/// <summary>The row that says the index did not answer. It opens Windows' indexing settings.</summary>
internal sealed record IndexOffResult() : QuickResult("indexoff", "");

/// <summary>Files of the Windows index, by name or (<paramref name="contents"/>) by what is in them.</summary>
internal sealed class WindowsSearchSource(Func<WindowsSearchIndex?> index, FileSearchSettings settings, bool contents,
    Func<IReadOnlyDictionary<string, double>>? scores = null, TimeSpan? patience = null) : IQuickSource
{
    /// <summary>A provider that hangs must not hold Enter back for ever.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    public bool Files => true;

    public IReadOnlyList<QuickResult> Find(string query, CancellationToken cancel)
    {
        if (settings.Off || index() is not { } windows) return [];
        var (names, text) = windows.Ask(query, settings.ExcludedFolders, cancel);
        var asked = contents ? text : names;
        bool answered;
        try { answered = asked.Wait(patience ?? Patience, cancel); }
        catch (OperationCanceledException) { return []; }
        // Too slow is said like off: files are missing either way.
        if (!answered || asked.Result is not { } paths) return contents ? [] : [new IndexOffResult()];
        return Rows(paths, contents ? null : query, settings, scores);
    }

    /// <summary>
    /// The rows of the paths a file index answered, without the excluded folders. With <paramref name="byName"/>, the typed text:
    /// links to apps first, then a name that starts with it, then the most used, else in the order they came. Without it they
    /// are content matches.
    /// </summary>
    internal static IReadOnlyList<QuickResult> Rows(IReadOnlyList<string> paths, string? byName, FileSearchSettings settings,
        Func<IReadOnlyDictionary<string, double>>? scores)
    {
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        var found = paths.Where(path => !settings.Excludes(path)).Select(SearchWidget.Found).OfType<SearchWidget.Entry>()
            .Select(f => byName is null ? new FileResult(f, Content: true)
                : new FileResult(f, QuickSearchActions.NameRank(f.Name, byName, compare), scores?.Invoke().GetValueOrDefault(AppUsage.FileKey(f.Path)) ?? 0));
        if (byName is not null) found = found.OrderBy(f => !f.File.IsApp).ThenBy(f => f.Rank).ThenByDescending(f => f.Use);
        return [.. found.Take(QuickSearchEngine.MaxResults * 2)];
    }
}
