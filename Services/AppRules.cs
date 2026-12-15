using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>
/// Per-app rules saved in settings.json (<see cref="Preferences.WindowRules"/>): where the app opens (the older rule), whether it
/// is left out of the dock's running apps, and whether the dock steps aside while the app is in front.
/// A rule belongs to the program (or the Windows app id for store and web apps) the user right-clicked.
/// </summary>
internal static class AppRules
{
    /// <summary>The rule for a window: its program path, or the app it is (a store or web app), whichever was saved.</summary>
    internal static AppWindowRule? Find(IReadOnlyDictionary<string, AppWindowRule> rules, TrackedWindow window)
    {
        if (rules.Count == 0) return null;
        if (window.ExecutablePath is { } path && rules.TryGetValue(path, out var byPath)) return byPath;
        foreach (var (key, rule) in rules)
            if (window.MatchesTarget(key)) return rule;
        return null;
    }

    internal static bool HiddenFromDock(IReadOnlyDictionary<string, AppWindowRule> rules, TrackedWindow window) =>
        Find(rules, window)?.HideFromDock == true;

    internal static bool HidesDockInFront(IReadOnlyDictionary<string, AppWindowRule> rules, TrackedWindow? window) =>
        window is not null && Find(rules, window)?.AutoHideInFront == true;

    internal static bool AnyHidesDockInFront(IReadOnlyDictionary<string, AppWindowRule> rules) => rules.Values.Any(rule => rule.AutoHideInFront);

    /// <summary>Saves a rule, or removes the entry when nothing is set any more (so the file never fills with empty rules).</summary>
    internal static void Set(IDictionary<string, AppWindowRule> rules, string key, AppWindowRule rule)
    {
        if (rule.IsEmpty) rules.Remove(key);
        else rules[key] = rule;
    }
}
