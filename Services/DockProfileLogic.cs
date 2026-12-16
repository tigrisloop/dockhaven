using System.Globalization;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>What is true right now, for rule matching.</summary>
public sealed record ProfileContext(IReadOnlyCollection<string> DisplayKeys, string? Wifi, TimeSpan TimeOfDay);

/// <summary>
/// The rules of Smart Dock Profiles. Pure (no timers, no Windows calls). Switching never deletes pins: the shortcuts on the dock are first
/// saved into the profile that was active, then the target profile's own shortcuts are loaded. A manual choice stays until a rule's answer changes.
/// </summary>
public static class DockProfileLogic
{
    public const int MaxProfiles = 12, MaxRules = 24;
    public static readonly string[] Kinds = ["display", "wifi", "time"];

    public static bool Matches(ProfileRule rule, ProfileContext context) => rule.Kind switch
    {
        "display" => context.DisplayKeys.Contains(rule.Value, StringComparer.OrdinalIgnoreCase),
        "wifi" => context.Wifi is { Length: > 0 } wifi && string.Equals(wifi, rule.Value, StringComparison.Ordinal),
        "time" => InRange(rule.Value, context.TimeOfDay),
        _ => false
    };

    /// <summary>"22:00-06:00" contains 23:30 and 05:00. Anything that is not two times gives false.</summary>
    public static bool InRange(string value, TimeSpan now)
    {
        var parts = value.Split('-');
        if (parts.Length != 2 || !TimeSpan.TryParseExact(parts[0].Trim(), @"h\:mm", CultureInfo.InvariantCulture, out var from)
            || !TimeSpan.TryParseExact(parts[1].Trim(), @"h\:mm", CultureInfo.InvariantCulture, out var to)) return false;
        if (from == to) return false;
        return from < to ? now >= from && now < to : now >= from || now < to;
    }

    /// <summary>True for "HH:mm-HH:mm" with two different times.</summary>
    public static bool ValidTime(string value)
    {
        var parts = value.Split('-');
        return parts.Length == 2 && TimeSpan.TryParseExact(parts[0].Trim(), @"h\:mm", CultureInfo.InvariantCulture, out var from)
            && TimeSpan.TryParseExact(parts[1].Trim(), @"h\:mm", CultureInfo.InvariantCulture, out var to) && from != to;
    }

    /// <summary>The profile the first matching rule points to (rules are in the user's order), or null when none matches.</summary>
    public static string? Choose(IReadOnlyList<ProfileRule>? rules, IReadOnlyList<DockProfile>? profiles, ProfileContext context) =>
        (rules ?? []).FirstOrDefault(r => profiles?.Any(p => p.Name == r.Profile) == true && Matches(r, context))?.Profile;

    /// <summary>
    /// The profile to switch to now, or null to leave things alone. Acts only when the rules' answer changed since last time
    /// (<paramref name="lastAuto"/>), so a profile picked by hand stays until the next trigger.
    /// </summary>
    public static string? Decide(DockProfileSettings settings, ProfileContext context, out string newLastAuto)
    {
        var auto = Choose(settings.Rules, settings.Profiles, context) ?? "";
        newLastAuto = auto;
        if (!settings.Enabled || auto == settings.LastAuto) return null;
        return auto.Length > 0 && auto != settings.Active ? auto : null;
    }

    /// <summary>Saves the dock's current shortcuts into the active profile (creating it) and returns the shortcuts of <paramref name="target"/>. Never drops a profile.</summary>
    public static (DockProfileSettings Settings, IReadOnlyList<DockShortcut> Load) Switch(DockProfileSettings settings, IReadOnlyList<DockShortcut> currentShortcuts, string target)
    {
        var profiles = (settings.Profiles ?? []).ToList();
        if (settings.Active.Length > 0)
        {
            var at = profiles.FindIndex(p => p.Name == settings.Active);
            var saved = new DockProfile(settings.Active, currentShortcuts);
            if (at >= 0) profiles[at] = saved; else profiles.Add(saved);
        }
        var next = profiles.FirstOrDefault(p => p.Name == target);
        if (next is null) { next = new DockProfile(target, []); profiles.Add(next); }
        return (settings with { Active = target, Profiles = profiles }, next.Shortcuts ?? []);
    }

    /// <summary>Settings come from a file (backups, imports): names are plain short text, limits apply, rules must point to a profile, shortcuts must pass <see cref="ShortcutPolicy"/>.</summary>
    public static DockProfileSettings Clean(DockProfileSettings? settings)
    {
        if (settings is null) return new();
        static string Name(string? text) => new string((text ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim() is { Length: > 0 } t ? t[..Math.Min(t.Length, 40)] : "";
        var profiles = new List<DockProfile>();
        foreach (var profile in settings.Profiles ?? [])
        {
            var name = Name(profile.Name);
            if (name.Length == 0 || profiles.Any(p => p.Name == name) || profiles.Count >= MaxProfiles) continue;
            var shortcuts = (profile.Shortcuts ?? []).Where(s => s is not null && ShortcutPolicy.Allowed(s.Target)).Take(60)
                .Select(s => new DockShortcut(Name(s.Name) is { Length: > 0 } n ? n : s.Target, s.Target, null)).ToList(); // no command lines from a file
            profiles.Add(new DockProfile(name, shortcuts));
        }
        var rules = (settings.Rules ?? []).Where(r => r is not null && Kinds.Contains(r.Kind) && profiles.Any(p => p.Name == r.Profile)
            && r.Value is { Length: > 0 and <= 400 } && (r.Kind != "time" || ValidTime(r.Value)))
            .Take(MaxRules).ToList();
        var active = Name(settings.Active);
        return settings with { Active = profiles.Any(p => p.Name == active) ? active : "", Profiles = profiles, Rules = rules, LastAuto = Name(settings.LastAuto) };
    }
}
