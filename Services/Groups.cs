using System.Text.RegularExpressions;

namespace Dockhaven.Services;

/// <summary>One app, file or folder inside a dock group.</summary>
public sealed record AppGroupApp(string Name, string Target);

/// <summary>A named group of apps on the dock ("sub-dock"): one icon that opens its apps as a small grid.</summary>
public sealed record AppGroup(string Id, string Name, IReadOnlyList<AppGroupApp>? Apps = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<AppGroupApp> Members => Apps ?? [];
}

/// <summary>
/// Rules for dock groups. A group is a pinned dock item whose target is "dockhaven-group:" and its id (so it is saved, ordered,
/// removed and backed up like any pinned item); its apps live in the settings file next to it. Groups cannot hold groups.
/// </summary>
internal static class Groups
{
    internal const string Prefix = "dockhaven-group:";
    internal const int MaxGroups = 20, MaxApps = 24;
    private static readonly Regex Id = new("^[0-9a-f]{8,32}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static bool IsGroupTarget(string? target) =>
        target is not null && target.StartsWith(Prefix, StringComparison.Ordinal) && Id.IsMatch(target[Prefix.Length..]);

    internal static string TargetFor(string id) => Prefix + id;
    internal static string? IdOf(string? target) => IsGroupTarget(target) ? target![Prefix.Length..] : null;
    internal static string NewId() => Guid.NewGuid().ToString("N")[..12];

    internal static AppGroup? Find(IReadOnlyList<AppGroup>? groups, string? id) => groups?.FirstOrDefault(group => group.Id == id);

    /// <summary>Whatever a settings file or backup holds, cut down to groups that are safe to show: valid ids, clean names, allowed targets, sensible counts.</summary>
    internal static IReadOnlyList<AppGroup>? Clean(IReadOnlyList<AppGroup>? groups)
    {
        if (groups is null) return null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var clean = new List<AppGroup>();
        foreach (var group in groups)
        {
            if (clean.Count >= MaxGroups) break;
            if (group is null || group.Id is null || !Id.IsMatch(group.Id) || !seen.Add(group.Id)) continue;
            var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var apps = new List<AppGroupApp>();
            foreach (var app in group.Members)
            {
                if (apps.Count >= MaxApps) break;
                if (app is null || !Acceptable(app.Target) || !targets.Add(app.Target)) continue;
                apps.Add(new AppGroupApp(ThemeFile.CleanName(app.Name) ?? System.IO.Path.GetFileNameWithoutExtension(app.Target.TrimEnd('\\')), app.Target));
            }
            clean.Add(new AppGroup(group.Id, ThemeFile.CleanName(group.Name) ?? DefaultName, apps));
        }
        return clean;
    }

    internal const string DefaultName = "Apps";

    /// <summary>Allowed on the dock at all, and not itself a group.</summary>
    internal static bool Acceptable(string? target) => !string.IsNullOrWhiteSpace(target) && target.Length <= 1024 && !IsGroupTarget(target) && !target.StartsWith("dockhaven-", StringComparison.Ordinal) && ShortcutPolicy.Allowed(target);

    internal static IReadOnlyList<AppGroup> With(IReadOnlyList<AppGroup>? groups, AppGroup group) =>
        (groups ?? []).Any(g => g.Id == group.Id) ? groups!.Select(g => g.Id == group.Id ? group : g).ToArray() : [.. groups ?? [], group];

    internal static IReadOnlyList<AppGroup>? Without(IReadOnlyList<AppGroup>? groups, string id)
    {
        var rest = (groups ?? []).Where(g => g.Id != id).ToArray();
        return rest.Length == 0 ? null : rest;
    }

    /// <summary>The group with the app added; null when it is already in, not allowed, or the group is full.</summary>
    internal static AppGroup? Add(AppGroup group, string name, string target)
    {
        if (!Acceptable(target) || group.Members.Count >= MaxApps || group.Members.Any(m => string.Equals(m.Target, target, StringComparison.OrdinalIgnoreCase))) return null;
        return group with { Apps = [.. group.Members, new AppGroupApp(ThemeFile.CleanName(name) ?? System.IO.Path.GetFileNameWithoutExtension(target.TrimEnd('\\')), target)] };
    }

    /// <summary>The groups that still have a dock item (removing the item removes its group).</summary>
    internal static IReadOnlyList<AppGroup>? Prune(IReadOnlyList<AppGroup>? groups, IEnumerable<string> pinnedTargets)
    {
        if (groups is null) return null;
        var pinned = pinnedTargets.Select(IdOf).Where(id => id is not null).ToHashSet();
        var kept = groups.Where(group => pinned.Contains(group.Id)).ToArray();
        return kept.Length == 0 ? null : kept;
    }

    internal static AppGroup Remove(AppGroup group, string target) =>
        group with { Apps = group.Members.Where(m => !string.Equals(m.Target, target, StringComparison.OrdinalIgnoreCase)).ToArray() };

    /// <summary>The group renamed; unchanged when nothing usable was typed.</summary>
    internal static AppGroup Rename(AppGroup group, string? typed) => ThemeFile.CleanName(typed) is { } name ? group with { Name = name } : group;
}
