using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Dockhaven.Services;

/// <summary>An action a plugin can ask for: open a web address, or copy a text. Nothing else exists in v1 (see docs/PLUGIN_SDK.md).</summary>
internal sealed record PluginAction(string Type, string Value)
{
    internal const string OpenUrl = "open-url", CopyText = "copy-text";
    internal string? Host => Type == OpenUrl && Uri.TryCreate(Value, UriKind.Absolute, out var uri) ? uri.Host : null;
}

internal sealed record PluginSearchEntry(string Title, IReadOnlyList<string> Keywords, PluginAction Action);
internal sealed record PluginPanelAction(string Label, PluginAction Action);
internal sealed record PluginPanel(string Title, IReadOnlyList<string> Lines, IReadOnlyList<PluginPanelAction> Actions);

internal sealed record PluginManifest(string Id, string Name, string Version, string Author, string Description,
    IReadOnlyList<PluginSearchEntry> Search, PluginPanel? Panel, string Hash)
{
    /// <summary>The web sites this plugin can open (for the warning and the tooltips).</summary>
    internal IReadOnlyList<string> Hosts => [.. Search.Select(s => s.Action.Host).Concat((Panel?.Actions ?? []).Select(a => a.Action.Host))
        .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
}

/// <summary>Why a plugin folder could not be used (the text is the UiText key "PluginProblem_" + name).</summary>
internal enum PluginProblem { None, NoFile, TooLarge, NotJson, WrongFormat, NewerVersion, BadId, IdMismatch, BadField, Link }

/// <summary>One folder found in the plugins folder.</summary>
internal sealed record PluginInfo(string Folder, PluginManifest? Manifest, PluginProblem Problem);

/// <summary>The saved "this plugin was enabled" (the id and the hash of the exact plugin.json the user agreed to).</summary>
public sealed record PluginApproval(string Id, string Hash);

/// <summary>
/// Reads declarative plugins (docs/PLUGIN_SDK.md). A plugin is untrusted data: size and length limits, strict shapes, only two actions, only
/// http/https addresses, no links, and nothing is enabled unless the user enabled that exact file.
/// </summary>
internal static class Plugins
{
    internal const int MaxPlugins = 50, MaxBytes = 64 * 1024, MaxSearch = 50, MaxActions = 20, MaxLines = 20, MaxKeywords = 8;
    internal const string FileName = "plugin.json", Format = "dockhaven-plugin";
    private static readonly Regex Id = new("^[a-z0-9][a-z0-9-]{2,39}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex HashText = new("^[0-9a-f]{32}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static string Folder => Path.Combine(App.DataDirectory, "plugins");

    internal static string HashOf(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..32].ToLowerInvariant();

    // ---- Parsing ---------------------------------------------------------------------------

    internal static (PluginManifest? Manifest, PluginProblem Problem) Parse(byte[] bytes, string folderName)
    {
        if (bytes.Length > MaxBytes) return (null, PluginProblem.TooLarge);
        try
        {
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8, AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return (null, PluginProblem.NotJson);
            if (Text(root, "format", 40) != Format) return (null, PluginProblem.WrongFormat);
            if (!root.TryGetProperty("formatVersion", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number)) return (null, PluginProblem.WrongFormat);
            if (number > 1) return (null, PluginProblem.NewerVersion);
            if (number != 1) return (null, PluginProblem.WrongFormat);
            var id = Text(root, "id", 40);
            if (id is null || !Id.IsMatch(id)) return (null, PluginProblem.BadId);
            if (!string.Equals(id, folderName, StringComparison.Ordinal)) return (null, PluginProblem.IdMismatch);
            var name = Clean(Text(root, "name", 60));
            if (name is null) return (null, PluginProblem.BadField);

            var search = new List<PluginSearchEntry>();
            if (root.TryGetProperty("search", out var list))
            {
                if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > MaxSearch) return (null, PluginProblem.BadField);
                foreach (var item in list.EnumerateArray())
                {
                    var title = Clean(Text(item, "title", 80));
                    var action = ParseAction(item);
                    if (title is null || action is null) return (null, PluginProblem.BadField);
                    var keywords = new List<string>();
                    if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("keywords", out var words))
                    {
                        if (words.ValueKind != JsonValueKind.Array || words.GetArrayLength() > MaxKeywords) return (null, PluginProblem.BadField);
                        foreach (var word in words.EnumerateArray())
                            if (word.ValueKind == JsonValueKind.String && Clean(word.GetString(), 30) is { } keyword) keywords.Add(keyword);
                            else return (null, PluginProblem.BadField);
                    }
                    search.Add(new PluginSearchEntry(title, keywords, action));
                }
            }

            PluginPanel? panel = null;
            if (root.TryGetProperty("panel", out var panelElement))
            {
                if (panelElement.ValueKind != JsonValueKind.Object) return (null, PluginProblem.BadField);
                var title = Clean(Text(panelElement, "title", 60));
                if (title is null) return (null, PluginProblem.BadField);
                var lines = new List<string>();
                if (panelElement.TryGetProperty("lines", out var rows))
                {
                    if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > MaxLines) return (null, PluginProblem.BadField);
                    foreach (var row in rows.EnumerateArray())
                        if (row.ValueKind == JsonValueKind.String && Clean(row.GetString(), 200, allowEmpty: true) is { } line) lines.Add(line);
                        else return (null, PluginProblem.BadField);
                }
                var actions = new List<PluginPanelAction>();
                if (panelElement.TryGetProperty("actions", out var buttons))
                {
                    if (buttons.ValueKind != JsonValueKind.Array || buttons.GetArrayLength() > MaxActions) return (null, PluginProblem.BadField);
                    foreach (var button in buttons.EnumerateArray())
                    {
                        var label = Clean(Text(button, "label", 60));
                        var action = ParseAction(button);
                        if (label is null || action is null) return (null, PluginProblem.BadField);
                        actions.Add(new PluginPanelAction(label, action));
                    }
                }
                panel = new PluginPanel(title, lines, actions);
            }
            return (new PluginManifest(id, name, Clean(Text(root, "version", 40), 40, allowEmpty: true) ?? "", Clean(Text(root, "author", 40), 40, allowEmpty: true) ?? "",
                Clean(Text(root, "description", 200), 200, allowEmpty: true) ?? "", search, panel, HashOf(bytes)), PluginProblem.None);
        }
        catch (JsonException) { return (null, PluginProblem.NotJson); }
    }

    private static string? Text(JsonElement element, string name, int max) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { } text && text.Length <= max * 4 ? text : null;

    /// <summary>A text without control characters, trimmed and cut to <paramref name="max"/>; null when nothing is left (unless empty is allowed).</summary>
    internal static string? Clean(string? text, int max = 80, bool allowEmpty = false)
    {
        if (text is null) return null;
        var clean = new string([.. text.Where(c => !char.IsControl(c))]).Trim();
        if (clean.Length > max) clean = clean[..max].TrimEnd();
        return clean.Length == 0 && !allowEmpty ? null : clean;
    }

    private static PluginAction? ParseAction(JsonElement owner)
    {
        if (owner.ValueKind != JsonValueKind.Object || !owner.TryGetProperty("action", out var action) || action.ValueKind != JsonValueKind.Object) return null;
        switch (Text(action, "type", 20))
        {
            case PluginAction.OpenUrl:
                return SafeUrl(Text(action, "url", 2048)) is { } url ? new PluginAction(PluginAction.OpenUrl, url) : null;
            case PluginAction.CopyText:
                var text = Text(action, "text", 2000);
                return text is { Length: > 0 and <= 2000 } && !text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')) ? new PluginAction(PluginAction.CopyText, text) : null;
            default: return null;
        }
    }

    /// <summary>An absolute http or https address with a host and no user name or password, or null.</summary>
    internal static string? SafeUrl(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2048 || text.Any(char.IsControl) || text.Any(char.IsWhiteSpace)) return null;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0 || uri.UserInfo.Length > 0) return null;
        return ShortcutPolicy.Allowed(uri.AbsoluteUri) ? uri.AbsoluteUri : null;
    }

    // ---- Disk ------------------------------------------------------------------------------

    /// <summary>The folders in the plugins folder (at most <see cref="MaxPlugins"/>), each read as far as it can be. Links are ignored.</summary>
    internal static IReadOnlyList<PluginInfo> Discover(string root)
    {
        var found = new List<PluginInfo>();
        try
        {
            if (!Directory.Exists(root)) return found;
            foreach (var directory in Directory.EnumerateDirectories(root).Order(StringComparer.OrdinalIgnoreCase).Take(MaxPlugins))
            {
                var name = Path.GetFileName(directory);
                var info = new DirectoryInfo(directory);
                if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) { found.Add(new PluginInfo(name, null, PluginProblem.Link)); continue; }
                var file = new FileInfo(Path.Combine(directory, FileName));
                if (!file.Exists) { found.Add(new PluginInfo(name, null, PluginProblem.NoFile)); continue; }
                if (file.Attributes.HasFlag(FileAttributes.ReparsePoint)) { found.Add(new PluginInfo(name, null, PluginProblem.Link)); continue; }
                if (file.Length > MaxBytes) { found.Add(new PluginInfo(name, null, PluginProblem.TooLarge)); continue; }
                try
                {
                    var (manifest, problem) = Parse(File.ReadAllBytes(file.FullName), name);
                    found.Add(new PluginInfo(name, manifest, problem));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { found.Add(new PluginInfo(name, null, PluginProblem.NoFile)); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write("Plugins folder: " + ex.Message); }
        return found;
    }

    // ---- Approval --------------------------------------------------------------------------

    internal static IReadOnlyList<PluginApproval>? CleanApprovals(IReadOnlyList<PluginApproval>? approvals)
    {
        if (approvals is null) return null;
        var clean = approvals.Where(a => a is not null && a.Id is not null && a.Hash is not null && Id.IsMatch(a.Id) && HashText.IsMatch(a.Hash))
            .DistinctBy(a => a.Id, StringComparer.Ordinal).Take(MaxPlugins).ToArray();
        return clean.Length == 0 ? null : clean;
    }

    internal static bool IsEnabled(PluginManifest manifest, IReadOnlyList<PluginApproval>? approvals) =>
        approvals?.Any(a => a.Id == manifest.Id && a.Hash == manifest.Hash) == true;

    internal static IReadOnlyList<PluginApproval>? Enable(IReadOnlyList<PluginApproval>? approvals, PluginManifest manifest) =>
        CleanApprovals([.. (approvals ?? []).Where(a => a.Id != manifest.Id), new PluginApproval(manifest.Id, manifest.Hash)]);

    internal static IReadOnlyList<PluginApproval>? Disable(IReadOnlyList<PluginApproval>? approvals, string id) =>
        CleanApprovals((approvals ?? []).Where(a => a.Id != id).ToArray());

    // ---- Running ---------------------------------------------------------------------------

    private static IReadOnlyList<PluginInfo>? _loaded;

    /// <summary>What is in the plugins folder (read once; <see cref="Refresh"/> reads it again).</summary>
    internal static IReadOnlyList<PluginInfo> Loaded => _loaded ??= Discover(Folder);
    internal static void Refresh() => _loaded = Discover(Folder);
    internal static void UseForTests(IReadOnlyList<PluginInfo>? loaded) => _loaded = loaded;

    internal static Func<IReadOnlyList<PluginApproval>?> ApprovalSource { get; set; } = () => (System.Windows.Application.Current as App)?.FeaturePreferences.Current.EnabledPlugins;

    /// <summary>The plugins the user enabled (and whose file is unchanged since).</summary>
    internal static IReadOnlyList<PluginManifest> EnabledNow()
    {
        var approvals = ApprovalSource();
        return approvals is null ? [] : [.. Loaded.Select(p => p.Manifest).OfType<PluginManifest>().Where(m => IsEnabled(m, approvals))];
    }

    internal const string SearchPrefix = "dockhaven-plugin:";

    /// <summary>Quick Search rows from the enabled plugins: found by title or keyword; the site an address opens is part of the row.</summary>
    internal static IEnumerable<(QuickSearchActions.Entry Action, string Title, int Rank)> FindSearch(string query, CompareInfo compare)
    {
        foreach (var plugin in EnabledNow())
            for (var i = 0; i < plugin.Search.Count; i++)
            {
                var entry = plugin.Search[i];
                var rank = QuickSearchActions.NameRank(entry.Title, query, compare);
                foreach (var keyword in entry.Keywords)
                    if (QuickSearchActions.NameRank(keyword, query, compare) is var byKeyword && byKeyword != int.MaxValue) rank = Math.Min(rank, byKeyword + 2);
                if (rank == int.MaxValue) continue;     // no match (never add to this value: it would wrap around)
                var title = entry.Action.Host is { } host ? entry.Title + "  ·  " + host : entry.Title;
                yield return (new QuickSearchActions.Entry(() => title, "IconApps", SearchPrefix + plugin.Id + ":" + i, SettingsKind.Plugin), title, rank + 3);
            }
    }

    /// <summary>The action for a Quick Search target "dockhaven-plugin:id:index", looked up in the enabled plugins (never taken from the target text).</summary>
    internal static PluginAction? ActionFor(string target)
    {
        if (!target.StartsWith(SearchPrefix, StringComparison.Ordinal)) return null;
        var parts = target[SearchPrefix.Length..].Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var index)) return null;
        var plugin = EnabledNow().FirstOrDefault(p => p.Id == parts[0]);
        return plugin is not null && index < plugin.Search.Count ? plugin.Search[index].Action : null;
    }

    /// <summary>Does what a plugin asked, after checking it again: an address must still be a safe http or https one.</summary>
    internal static bool Run(PluginAction action, Action<string, string> hud)
    {
        switch (action.Type)
        {
            case PluginAction.OpenUrl when SafeUrl(action.Value) is { } url:
                Dockhaven.Widgets.Ui.Open(url);
                return true;
            case PluginAction.CopyText when action.Value.Length is > 0 and <= 2000:
                try { System.Windows.Clipboard.SetText(action.Value); hud("IconCopy", UiText.Get("PluginCopied")); return true; }
                catch (System.Runtime.InteropServices.COMException) { return false; }   // another program holds the clipboard
            default: return false;
        }
    }
}
