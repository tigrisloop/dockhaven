using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Dockhaven.Widgets;

namespace Dockhaven.Services;

/// <summary>One row Quick Search can show. Plain data: a source makes it off the UI thread, the window draws and opens it.</summary>
internal abstract record QuickResult(string Id, string Title);
/// <summary>An answer of the calculator. <paramref name="Copy"/> is null while there is none yet; <paramref name="Pending"/> ends when to ask again.</summary>
internal sealed record SumResult(string Value, string Detail = "", string? Copy = null, Task? Pending = null) : QuickResult("math", Value);
/// <summary>A web search. A <paramref name="Keyword"/> one ("yt lofi") is shown first, the plain one last.</summary>
internal sealed record WebResult(string Id, string Title, string Detail, string Url, bool Keyword) : QuickResult(Id, Title);
/// <summary>An action or an app. These share one list, ordered by <paramref name="Rank"/>: how well the name matches.</summary>
internal abstract record MatchResult(string Id, string Title, int Rank, double Use) : QuickResult(Id, Title);
internal sealed record ActionResult(QuickSearchActions.Entry Action, string Name, int Rank, double Use = 0) : MatchResult("action:" + Action.Target, Name, Rank, Use);
internal sealed record AppResult(InstalledApp App, int Rank, double Use = 0) : MatchResult("app:" + App.Id, App.Name, Rank, Use);
/// <summary>A command for the window that was in front when Quick Search opened.</summary>
internal sealed record WindowResult(WindowCommand Command, string Name, int Rank, double Use = 0) : MatchResult("window:" + Command.Id, Name, Rank, Use);
/// <summary>
/// A file. <paramref name="Rank"/> says how well its name matches (as <see cref="MatchResult"/>) and <paramref name="Use"/> how
/// often it was opened; <paramref name="Content"/>: it was found by what is in it.
/// </summary>
internal sealed record FileResult(SearchWidget.Entry File, int Rank = int.MaxValue, double Use = 0, bool Content = false)
    : QuickResult("file:" + File.Path, File.Name);

/// <summary>
/// What is known about one typed text: the rows, whether files are still being listed, whether every source answered, and whether
/// the first row can no longer change (only sources of files are still out, and it is not a file or the web search).
/// </summary>
internal sealed record QuickSnapshot(IReadOnlyList<QuickResult> Results, bool Indexing, bool Complete, bool TopSettled = false);

internal interface IQuickSource
{
    /// <summary>
    /// Called off the UI thread, and not again for the same text. Null: there is nothing to search yet (the files are still being
    /// listed). A source that takes long stops when <paramref name="cancel"/> says so; its answer is then thrown away.
    /// </summary>
    IReadOnlyList<QuickResult>? Find(string query, CancellationToken cancel);

    /// <summary>Gives files only (and what says they are missing): its rows go under the sums, commands and apps.</summary>
    bool Files => false;
}

/// <summary>Asks every source at once, off the caller's thread, and puts their answers in one list.</summary>
internal sealed class QuickSearchEngine(params IQuickSource[] sources)
{
    internal const int MaxResults = 8;
    private const int MaxContent = 2;

    /// <summary>How long the list waits for the slowest source before it shows what the others found.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(60);

    /// <summary>
    /// Reports the list on the caller's context: once when every source has answered, sooner too when one is slow. Nothing is
    /// reported after <paramref name="cancel"/>. <paramref name="picked"/> gives the row the person picked, to keep it in the list.
    /// </summary>
    internal async Task SearchAsync(string query, Action<QuickSnapshot> publish, CancellationToken cancel, Func<QuickResult?>? picked = null)
    {
        var asked = sources.Select(source => Task.Run(() => Ask(source, query, cancel))).ToArray();
        await Task.WhenAny(Task.WhenAll(asked), Task.Delay(Patience, cancel));
        while (!cancel.IsCancellationRequested)
        {
            var waiting = asked.Where(task => !task.IsCompleted).ToArray();
            publish(Merge(asked.Where(task => task.IsCompleted).Select(task => task.Result), waiting.Length == 0, picked?.Invoke(),
                asked.Zip(sources).All(pair => pair.First.IsCompleted || pair.Second.Files)));
            if (waiting.Length == 0) return;
            await Task.WhenAny(waiting);
        }
    }

    private static (IReadOnlyList<QuickResult> Results, bool NotReady) Ask(IQuickSource source, string query, CancellationToken cancel)
    {
        try
        {
            return source.Find(query, cancel) is { } found ? (found, false) : ([], true);
        }
        catch (Exception ex)
        {
            // One broken source must not take the whole search with it.
            Trace.TraceWarning("Quick Search: {0} failed: {1}", source.GetType().Name, ex.Message);
            return ([], false);
        }
    }

    /// <summary>
    /// The one rule for the list. Seven places above the plain web search:
    /// 1. Sum, web keyword, then actions, window commands and apps by match, the most used first, then actions first, shorter
    ///    names first.
    /// 2. Files get what is left (a link to an app that is shown is left out), one row a path or app. Name matches of all sources
    ///    together: links to apps first, then the better match, then the more used, else in the order of the sources.
    /// 3. Up to <see cref="MaxContent"/> of those places are for files found by their contents, never the only one a name could
    ///    have; they also get what names leave.
    /// 4. The picked row does not leave the list: it takes the last place.
    /// </summary>
    private static QuickSnapshot Merge(IEnumerable<(IReadOnlyList<QuickResult> Results, bool NotReady)> answers, bool complete,
        QuickResult? picked, bool onlyFilesOut)
    {
        var given = answers.ToList();
        var all = given.SelectMany(answer => answer.Results).ToList();
        var rows = all.OfType<SumResult>().Cast<QuickResult>()
            .Concat(all.OfType<WebResult>().Where(web => web.Keyword))
            .Concat(all.OfType<MatchResult>().OrderBy(m => m.Rank).ThenByDescending(m => m.Use).ThenBy(m => m is AppResult).ThenBy(m => m.Title.Length))
            .Take(MaxResults - 1).ToList();
        var apps = rows.OfType<AppResult>().Select(app => app.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // The sort is stable, so the sources' order breaks the last ties. The same file or app: its best row stays.
        var files = all.OfType<FileResult>()
            .OrderBy(f => f.Content).ThenBy(f => !f.File.IsApp).ThenBy(f => f.Rank).ThenByDescending(f => f.Use)
            .DistinctBy(f => f.File.Path, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(f => f.File.IsApp ? f.File.Name : f.File.Path, StringComparer.OrdinalIgnoreCase)   // two Start menus, one app
            .Where(f => !(f.File.IsApp && apps.Contains(f.File.Name))).ToList();
        var places = MaxResults - 1 - rows.Count;
        var named = files.Count(f => !f.Content);
        var kept = Math.Min(files.Count - named, Math.Clamp(named > 0 ? places - 1 : places, 0, MaxContent));
        var shown = Math.Min(named, places - kept);
        rows.AddRange(files.Take(shown));
        rows.AddRange(files.Skip(named).Take(places - shown));
        if (picked is MatchResult or FileResult && !rows.Exists(row => row.Id == picked.Id))
        {
            if (rows.Count == MaxResults - 1) rows.RemoveAt(rows.Count - 1);
            rows.Add(picked);
        }
        rows.AddRange(all.OfType<CaptureResult>());   // screenshot history: three at most, under all else that was found
        rows.AddRange(all.OfType<WebResult>().Where(web => !web.Keyword));
        rows.AddRange(all.OfType<IndexOffResult>());   // last, so Enter still does what it did
        rows.AddRange(all.OfType<MenuRow>());     // a ">" search has a list of its own, cut by its source
        var settled = onlyFilesOut && rows is [SumResult or MatchResult or WebResult { Keyword: true }, ..];
        return new(rows, given.Any(answer => answer.NotReady), complete, settled);
    }
}

/// <summary>
/// The calculator: times and days, units and currencies first (<see cref="CalcEngine"/> would read every "x" as a times sign),
/// then sums. What it needs from the settings and the region is read once, when the window opens.
/// </summary>
internal sealed class CalculatorSource(TimeProvider clock, bool metric, bool fahrenheit, string? ownRates, string regionCurrency, DailyRates rates) : IQuickSource
{
    private static readonly SearchValues<char> Operators = SearchValues.Create("+-*/×÷−–^%xX");
    // A date ("2026-12-25") or a phone number ("0770-123-4567", "+964-770-123-4567") is typed to find something. With spaces it is a sum.
    private static readonly Regex DateOrPhone = new(@"^(\d{4}-\d{1,2}-\d{1,2}|\d{1,2}-\d{1,2}-\d{4}|(0\d{2,}|\+\d+-\d+)(-\d+)+)$", RegexOptions.Compiled);
    private readonly Dictionary<string, double> _own = CurrencyRates.ParseCustom(ownRates);

    public IReadOnlyList<QuickResult> Find(string query, CancellationToken cancel) =>
        (DateAndZoneQuery.Answer(query, clock) ?? UnitConvert.Answer(query, metric, fahrenheit)
            ?? CurrencyQuery.Answer(query, rates, _own, regionCurrency) ?? Sum(query)) is { } answer
            ? [new SumResult(answer.Value, answer.Detail, answer.Copy, answer.Pending)] : [];

    /// <summary>A number alone is not a sum: it takes an operator too.</summary>
    private static CalcAnswer? Sum(string query)
    {
        if (!query.Any(char.IsDigit) || !query.AsSpan().ContainsAny(Operators) && !query.Contains("sqrt", StringComparison.OrdinalIgnoreCase)) return null;
        if (DateOrPhone.IsMatch(CalcEngine.AsciiDigits(query).Trim()) || CalcEngine.Evaluate(query) is not { } value) return null;
        var shown = Math.Round(value, 8).ToString("#,0.########", CultureInfo.CurrentCulture);
        return new(shown, Copy: SmartCalc.Copied(shown));
    }
}

/// <summary>The web: a keyword and words ("g cats", "yt lofi"; the list is in Settings), and the plain search.</summary>
internal sealed class WebSource(IReadOnlyList<WebKeyword> keywords) : IQuickSource
{
    public IReadOnlyList<QuickResult> Find(string query, CancellationToken cancel)
    {
        var found = new List<QuickResult>();
        if (WebSearchKeywords.TryBuildUrl(query, keywords) is { } url && keywords.First(k => k.Keyword.Equals(query.Split(' ')[0], StringComparison.OrdinalIgnoreCase)) is { } site)
            found.Add(new WebResult("web:" + site.Keyword, UiText.Format("WebSearchRow", query[(query.IndexOf(' ') + 1)..].Trim(), WebSearchKeywords.SiteName(site)),
                UiText.Get("WebSearchKind"), url, Keyword: true));
        found.Add(new WebResult("web", UiText.Format("QuickSearchWeb", query), "", "https://www.google.com/search?q=" + Uri.EscapeDataString(query), Keyword: false));
        return found;
    }
}

/// <summary>Windows pages and tools, commands, workspaces, plugins and Dockhaven's own pages: the best three.</summary>
internal sealed class ActionSource(Func<IReadOnlyDictionary<string, double>>? scores = null) : IQuickSource
{
    public IReadOnlyList<QuickResult> Find(string query, CancellationToken cancel) =>
    [
        .. QuickSearchActions.Find(query, CultureInfo.GetCultureInfo(UiText.ContentLanguage.IetfLanguageTag).CompareInfo)
            .Select(m => new ActionResult(m.Action, m.Title, m.Rank, scores?.Invoke().GetValueOrDefault(AppUsage.KeyOf(m.Action.Target)) ?? 0))
            .OrderBy(m => m.Rank).ThenByDescending(m => m.Use).ThenBy(m => m.Title.Length).Take(3)
    ];
}

/// <summary>Half, third, centre and the other window commands: the best three.</summary>
internal sealed class WindowCommandSource(Func<IReadOnlyDictionary<string, double>>? scores = null) : IQuickSource
{
    public IReadOnlyList<QuickResult> Find(string query, CancellationToken cancel) =>
    [
        .. WindowCommands.Find(query, CultureInfo.GetCultureInfo(UiText.ContentLanguage.IetfLanguageTag).CompareInfo)
            .Select(m => new WindowResult(m.Command, m.Title, m.Rank, scores?.Invoke().GetValueOrDefault(m.Command.UsageKey) ?? 0))
            .OrderBy(m => m.Rank).ThenByDescending(m => m.Use).ThenBy(m => m.Title.Length).Take(3)
    ];
}

/// <summary>The installed apps: the best five.</summary>
internal sealed class AppSource(Func<IReadOnlyList<InstalledApp>?> apps, Func<IReadOnlyDictionary<string, double>>? scores = null) : IQuickSource
{
    public IReadOnlyList<QuickResult> Find(string query, CancellationToken cancel) =>
    [
        .. (apps() ?? [])
            .Select(app => new AppResult(app, QuickSearchActions.NameRank(app.Name, query, CultureInfo.CurrentCulture.CompareInfo), scores?.Invoke().GetValueOrDefault(app.Id) ?? 0))
            .Where(m => m.Rank != int.MaxValue)
            .OrderBy(m => m.Rank).ThenByDescending(m => m.Use).ThenBy(m => m.Title.Length).Take(5)
    ];
}

/// <summary>Start menu links and the files of the user's own folders, without the excluded ones.</summary>
internal sealed class FileSource(Func<IReadOnlyList<SearchWidget.Entry>?> files, Func<IReadOnlyDictionary<string, double>>? scores = null, Func<string, bool>? excluded = null) : IQuickSource
{
    public bool Files => true;

    public IReadOnlyList<QuickResult>? Find(string query, CancellationToken cancel)
    {
        if (files() is not { } list) return null;
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        return
        [
            .. list.TakeWhile(_ => !cancel.IsCancellationRequested)
                .Select(f => (File: f, Rank: QuickSearchActions.NameRank(f.Name, query, compare)))
                .Where(m => m.Rank != int.MaxValue && excluded?.Invoke(m.File.Path) != true)
                .Select(m => new FileResult(m.File, m.Rank, scores?.Invoke().GetValueOrDefault(AppUsage.FileKey(m.File.Path)) ?? 0))
                .OrderBy(m => m.File.IsApp ? 0 : 1).ThenBy(m => m.Rank).ThenByDescending(m => m.Use).ThenBy(m => m.File.Name.Length)
                // More than there is room for: the engine still leaves out links to apps it shows.
                .Take(QuickSearchEngine.MaxResults * 2)
        ];
    }

    /// <summary>
    /// What a file result opens: the file when <see cref="ShortcutPolicy"/> allows a launch of it (or it is a folder on this PC),
    /// else only the folder it is in. A folder is given with its closing "\", so Windows cannot take "tools" for "tools.bat".
    /// </summary>
    internal static string? Opens(string path)
    {
        var folder = ShortcutPolicy.IsLocalFullPath(path) && Directory.Exists(path);
        if (!folder && ShortcutPolicy.Allowed(path)) return path;
        return Folder(folder ? path : Path.GetDirectoryName(path));
    }

    internal static string? Folder(string? path) => path is null || Path.EndsInDirectorySeparator(path) ? path : path + Path.DirectorySeparatorChar;

    internal static bool OnSystemDrive(string path) =>
        string.Equals(Path.GetPathRoot(path), Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase);
}
