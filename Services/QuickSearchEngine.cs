using System.Diagnostics;
using System.Globalization;
using System.IO;
using Dockhaven.Widgets;

namespace Dockhaven.Services;

/// <summary>One row Quick Search can show. Plain data: a source makes it off the UI thread, the window draws and opens it.</summary>
internal abstract record QuickResult(string Id, string Title);
internal sealed record SumResult(string Value) : QuickResult("math", Value);
/// <summary>A web search. A <paramref name="Keyword"/> one ("yt lofi") is shown first, the plain one last.</summary>
internal sealed record WebResult(string Id, string Title, string Detail, string Url, bool Keyword) : QuickResult(Id, Title);
/// <summary>An action or an app. These share one list, ordered by <paramref name="Rank"/>: how well the name matches.</summary>
internal abstract record MatchResult(string Id, string Title, int Rank, double Use) : QuickResult(Id, Title);
internal sealed record ActionResult(QuickSearchActions.Entry Action, string Name, int Rank, double Use = 0) : MatchResult("action:" + Action.Target, Name, Rank, Use);
internal sealed record AppResult(InstalledApp App, int Rank, double Use = 0) : MatchResult("app:" + App.Id, App.Name, Rank, Use);
internal sealed record FileResult(SearchWidget.Entry File) : QuickResult("file:" + File.Path, File.Name);

/// <summary>What is known about one typed text: the rows, whether files are still being listed, and whether every source answered.</summary>
internal sealed record QuickSnapshot(IReadOnlyList<QuickResult> Results, bool Indexing, bool Complete);

internal interface IQuickSource
{
    /// <summary>
    /// Called off the UI thread, and not again for the same text. Null: there is nothing to search yet (the files are still being
    /// listed). A source that takes long stops when <paramref name="cancel"/> says so; its answer is then thrown away.
    /// </summary>
    IReadOnlyList<QuickResult>? Find(string query, CancellationToken cancel);
}

/// <summary>Asks every source at once, off the caller's thread, and puts their answers in one list.</summary>
internal sealed class QuickSearchEngine(params IQuickSource[] sources)
{
    internal const int MaxResults = 8;

    /// <summary>How long the list waits for the slowest source before it shows what the others found.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(60);

    /// <summary>
    /// Reports the list on the caller's context: once when every source has answered, sooner too when one is slow. Nothing is
    /// reported after <paramref name="cancel"/>.
    /// </summary>
    internal async Task SearchAsync(string query, Action<QuickSnapshot> publish, CancellationToken cancel)
    {
        var asked = sources.Select(source => Task.Run(() => Ask(source, query, cancel))).ToArray();
        await Task.WhenAny(Task.WhenAll(asked), Task.Delay(Patience, cancel));
        while (!cancel.IsCancellationRequested)
        {
            var waiting = asked.Where(task => !task.IsCompleted).ToArray();
            publish(Merge(asked.Where(task => task.IsCompleted).Select(task => task.Result), waiting.Length == 0));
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
    /// Sum, web keyword, then actions and apps by match, the most used first, then actions first, shorter names first; files in the rows that are left (a
    /// link to an app that is shown is left out), and the plain web search always last.
    /// </summary>
    private static QuickSnapshot Merge(IEnumerable<(IReadOnlyList<QuickResult> Results, bool NotReady)> answers, bool complete)
    {
        var given = answers.ToList();
        var all = given.SelectMany(answer => answer.Results).ToList();
        var rows = all.OfType<SumResult>().Cast<QuickResult>()
            .Concat(all.OfType<WebResult>().Where(web => web.Keyword))
            .Concat(all.OfType<MatchResult>().OrderBy(m => m.Rank).ThenByDescending(m => m.Use).ThenBy(m => m is AppResult).ThenBy(m => m.Title.Length))
            .Take(MaxResults - 1).ToList();
        var apps = rows.OfType<AppResult>().Select(app => app.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
        rows.AddRange(all.OfType<FileResult>().Where(f => !(f.File.IsApp && apps.Contains(f.File.Name))).Take(MaxResults - 1 - rows.Count));
        rows.AddRange(all.OfType<WebResult>().Where(web => !web.Keyword));
        return new(rows, given.Any(answer => answer.NotReady), complete);
    }
}

/// <summary>"12*4+3" → "51" for simple sums typed into the box (digits, + - * / and parentheses).</summary>
internal sealed class CalculatorSource : IQuickSource
{
    public IReadOnlyList<QuickResult> Find(string query, CancellationToken cancel) => Calculate(query) is { } sum ? [new SumResult(sum)] : [];

    private static string? Calculate(string query)
    {
        var expression = query.Replace(',', '.').Replace('x', '*').Replace('×', '*').Replace('÷', '/');
        if (!expression.Any(char.IsDigit) || !expression.Any(c => "+-*/".Contains(c))) return null;
        if (expression.Any(c => !(char.IsDigit(c) || "+-*/(). ".Contains(c)))) return null;
        try
        {
            var value = Convert.ToDouble(new System.Data.DataTable().Compute(expression, null), CultureInfo.InvariantCulture);
            if (double.IsNaN(value) || double.IsInfinity(value)) return null;
            return Math.Round(value, 8).ToString("#,0.########", CultureInfo.CurrentCulture);
        }
        catch (Exception ex) when (ex is System.Data.EvaluateException or System.Data.SyntaxErrorException or InvalidCastException or OverflowException or DivideByZeroException or FormatException)
        {
            return null;
        }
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

/// <summary>Start menu links and the files of the user's own folders.</summary>
internal sealed class FileSource(Func<IReadOnlyList<SearchWidget.Entry>?> files, Func<IReadOnlyDictionary<string, double>>? scores = null) : IQuickSource
{
    public IReadOnlyList<QuickResult>? Find(string query, CancellationToken cancel)
    {
        if (files() is not { } list) return null;
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        return
        [
            .. list.TakeWhile(_ => !cancel.IsCancellationRequested)
                .Select(f => (File: f, At: compare.IndexOf(f.Name, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace)))
                .Where(m => m.At >= 0)
                .OrderBy(m => m.File.IsApp ? 0 : 1).ThenBy(m => m.At == 0 ? 0 : 1)
                .ThenByDescending(m => scores?.Invoke().GetValueOrDefault(AppUsage.FileKey(m.File.Path)) ?? 0).ThenBy(m => m.File.Name.Length)
                // More than there is room for: the engine still leaves out links to apps it shows.
                .Take(QuickSearchEngine.MaxResults * 2)
                .Select(m => new FileResult(m.File))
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
}
