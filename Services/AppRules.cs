using System.Windows;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>A window's place as parts of a display's work area, so that it means the same on a screen of another size.</summary>
internal sealed record AppWindowPosition(double X, double Y, double Width, double Height)
{
    private const double Smallest = 0.05;

    internal static AppWindowPosition From(Int32Rect frame, Int32Rect work) => new(
        (double)(frame.X - work.X) / work.Width, (double)(frame.Y - work.Y) / work.Height,
        (double)frame.Width / work.Width, (double)frame.Height / work.Height);

    internal Int32Rect On(Int32Rect work) => WindowPlacement.Fit(new(
        work.X + (int)Math.Round(X * work.Width), work.Y + (int)Math.Round(Y * work.Height),
        (int)Math.Round(Width * work.Width), (int)Math.Round(Height * work.Height)), work, center: false);

    /// <summary>A file is untrusted: the parts stay inside the work area, and a size of nothing is no place.</summary>
    internal AppWindowPosition? Clean()
    {
        if (!(Width > 0 && Height > 0 && double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Width) && double.IsFinite(Height))) return null;
        var (width, height) = (Math.Clamp(Width, Smallest, 1), Math.Clamp(Height, Smallest, 1));
        return new(Math.Clamp(X, 0, 1 - width), Math.Clamp(Y, 0, 1 - height), width, height);
    }
}

/// <summary>
/// Per-app rules saved in settings.json (<see cref="Preferences.WindowRules"/>): where the app opens (the older rule), whether it
/// is left out of the dock's running apps, and whether the dock steps aside while the app is in front.
/// A rule belongs to the program (or the Windows app id for store and web apps) the user right-clicked.
/// </summary>
internal static class AppRules
{
    /// <summary>The rule for a window: its program path, or the app it is (a store or web app), whichever was saved.</summary>
    internal static AppWindowRule? Find(IReadOnlyDictionary<string, AppWindowRule> rules, TrackedWindow window) =>
        FindKey(rules, window) is { } key ? rules[key] : null;

    /// <summary>The name the window's rule is saved under.</summary>
    internal static string? FindKey(IReadOnlyDictionary<string, AppWindowRule> rules, TrackedWindow window)
    {
        if (rules.Count == 0) return null;
        // The app it is goes before the program it runs in: an installed web app's rule before its browser's.
        foreach (var key in rules.Keys)
            if (InstalledApp.IsShellTarget(key) && window.MatchesTarget(key)) return key;
        if (window.ExecutablePath is { } path && rules.ContainsKey(path)) return path;
        foreach (var key in rules.Keys)
            if (window.MatchesTarget(key)) return key;
        return null;
    }

    /// <summary>The rules as they are used: every value in its range, without empty ones. For what a file holds.</summary>
    internal static Dictionary<string, AppWindowRule> Clean(IDictionary<string, AppWindowRule>? rules)
    {
        var clean = new Dictionary<string, AppWindowRule>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, rule) in rules ?? new Dictionary<string, AppWindowRule>())
            if (!string.IsNullOrWhiteSpace(key) && rule is not null && Clean(rule) is { IsEmpty: false } kept) clean[key] = kept;
        return clean;
    }

    internal static AppWindowRule Clean(AppWindowRule rule) => rule with
    {
        Display = rule.Display ?? "", // a file can hold null
        Opacity = rule.Opacity is <= 0 or >= 100 ? 0 : Math.Max(WindowOpacity.Least, rule.Opacity),
        Position = rule.Position?.Clean()
    };

    internal static bool HiddenFromDock(IReadOnlyDictionary<string, AppWindowRule> rules, TrackedWindow window) =>
        Find(rules, window)?.HideFromDock == true;

    internal static bool Floats(IReadOnlyDictionary<string, AppWindowRule> rules, TrackedWindow window) =>
        Find(rules, window)?.Float == true;

    internal static bool HidesDockInFront(IReadOnlyDictionary<string, AppWindowRule> rules, TrackedWindow? window) =>
        window is not null && Find(rules, window)?.AutoHideInFront == true;

    internal static bool AnyHidesDockInFront(IReadOnlyDictionary<string, AppWindowRule> rules) => rules.Values.Any(rule => rule.AutoHideInFront);

    /// <summary>Saves a rule, or removes the entry when nothing is set any more (so the file never fills with empty rules).</summary>
    internal static void Set(IDictionary<string, AppWindowRule> rules, string key, AppWindowRule rule)
    {
        rule = Clean(rule);
        if (rule.IsEmpty) rules.Remove(key);
        else rules[key] = rule;
    }
}
