namespace Dockhaven.Services;

/// <summary>The optional "recent apps" part of the dock: programs that were open and are not now, so one click starts them again. Pure, so it is tested.</summary>
internal static class RecentApps
{
    internal const int Kept = 8, Shown = 3;

    /// <summary>The list after these programs were seen running: newest first, no duplicates, at most <see cref="Kept"/>.</summary>
    internal static List<string> Seen(IEnumerable<string>? stored, IEnumerable<string> runningNow)
    {
        var list = new List<string>();
        foreach (var path in runningNow.Concat(stored ?? []))
            if (!string.IsNullOrWhiteSpace(path) && path.Length <= 1024 && !list.Contains(path, StringComparer.OrdinalIgnoreCase)) list.Add(path);
        return list.Take(Kept).ToList();
    }

    /// <summary>What to show: stored programs that are neither running nor pinned and still allowed, newest first, at most <see cref="Shown"/>.</summary>
    internal static List<string> Visible(IEnumerable<string>? stored, ISet<string> running, ISet<string> pinned, Func<string, bool> usable) =>
        (stored ?? []).Where(path => !running.Contains(path) && !pinned.Contains(path) && usable(path)).Take(Shown).ToList();

    /// <summary>A settings file may hold anything: keep strings, cap the list.</summary>
    internal static List<string> Clean(IEnumerable<string>? stored) =>
        Seen(stored?.Where(p => p is not null), []);
}
