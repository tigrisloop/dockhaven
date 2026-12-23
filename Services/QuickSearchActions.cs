using System.Globalization;
using System.IO;
using Dockhaven.Models;

namespace Dockhaven.Services;

internal static class QuickSearchActions
{
    /// <summary>A Quick Search result for a Windows Settings page, Control Panel item or tool (one list: <see cref="SettingsCatalog"/>).</summary>
    internal sealed record Entry(Func<string> Title, string Icon, string Target, SettingsKind Kind, params string[] Aliases);

    internal static bool IsKnownTarget(string? target) => SettingsCatalog.IsKnownTarget(target);

    internal static string Hint => Localize("Search apps, files, and settings, or calculate", "Uygulama, dosya ve ayar ara ya da hesapla",
        "ابحث عن التطبيقات والملفات والإعدادات أو احسب", "QuickSearchHint");
    internal static string TileTip => Localize(
        "Search apps, files, and Windows settings, or calculate (Alt+Shift+Space)",
        "Uygulama, dosya ve Windows ayarlarını ara ya da hesapla (Alt+Shift+Boşluk)",
        "ابحث عن التطبيقات والملفات وإعدادات ويندوز أو أجرِ عملية حسابية (Alt+Shift+Space)", "SearchTileTip");

    /// <summary>Prefix of the target of a result that runs a Windows command (lock, restart...) instead of opening something.</summary>
    internal const string CommandPrefix = "dockhaven-command:";

    /// <summary>The saved workspaces (supplied by the app), so a search can open one.</summary>
    internal static Func<IReadOnlyList<Workspace>?> WorkspaceSource { get; set; } = () => (System.Windows.Application.Current as App)?.FeaturePreferences.Current.Workspaces;

    /// <summary>The features' places are in the full dock's Settings window; the compact dock has a small one without them.</summary>
    private static bool OwnPagesOpen() => (System.Windows.Application.Current as App)?.FeatureDock is not null;

    internal static IEnumerable<(Entry Action, string Title, int Rank)> Find(string query, CompareInfo compare) =>
        FindWorkspaces(query, compare)
            .Concat(Plugins.FindSearch(query, compare))
            .Concat(SettingsCatalog.Find(query, compare).Select(m => (new Entry(() => m.Title, m.Item.Icon, m.Item.Target, m.Item.Kind), m.Title, m.Rank)))
            .Concat((OwnPagesOpen() ? FeaturePages.Find(query, compare) : []).Select(m => (new Entry(() => m.Title, "IconDock", m.Page.Target, SettingsKind.Dockhaven), m.Title, m.Rank)))
            .Concat(WindowsCommands.Find(query, compare).Select(m =>
                (new Entry(() => m.Title, m.Command.Icon, CommandPrefix + m.Command.Id, SettingsKind.Command), m.Title, m.Rank)));

    /// <summary>A workspace is found by its name, or (a little lower) by typing "workspace".</summary>
    internal static IEnumerable<(Entry Action, string Title, int Rank)> FindWorkspaces(string query, CompareInfo compare)
    {
        var generic = NameRank(UiText.Get("Workspaces"), query, compare) != int.MaxValue;
        foreach (var workspace in WorkspaceSource() ?? [])
        {
            var rank = NameRank(workspace.Name, query, compare);
            if (rank == int.MaxValue && !generic) continue;
            yield return (new Entry(() => workspace.Name, "IconApps", Workspaces.TargetFor(workspace.Id), SettingsKind.Workspace), workspace.Name, rank == int.MaxValue ? 6 : rank);
        }
    }

    internal static int NameRank(string name, string query, CompareInfo compare)
    {
        const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        return compare.IndexOf(name, query, options) switch
        {
            < 0 => int.MaxValue,
            0 when compare.Compare(name, query, options) == 0 => 0,
            0 => 2,
            _ => 4
        };
    }

    private static string Localize(string english, string turkish, string arabic, string? fallbackKey = null) => UiText.Current.Language switch
    {
        AppLanguage.English => english,
        AppLanguage.Turkish => turkish,
        AppLanguage.Arabic => arabic,
        _ => UiText.Translate(english) ?? (fallbackKey is null ? english : UiText.Get(fallbackKey))
    };
}
