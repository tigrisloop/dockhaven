using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>
/// The results pinned under the Quick Search box, in the order of their keys Alt+1 to Alt+9. A pin is a name and one target that
/// <see cref="ShortcutPolicy"/> allows: an app, a file, a folder or a Windows page. It never carries a command line.
/// </summary>
internal static class QuickSearchPins
{
    internal const int Max = 9;
    private const int MaxName = 200;

    /// <summary>The pins that may stand under the box. The same list comes back when nothing had to change.</summary>
    internal static IReadOnlyList<QuickSearchPin> Clean(IReadOnlyList<QuickSearchPin>? pins)
    {
        var good = (pins ?? [])
            .Where(pin => pin is { Name.Length: > 0 and <= MaxName } && Pinnable(pin.Target))
            .DistinctBy(pin => pin.Target, StringComparer.OrdinalIgnoreCase)
            .Take(Max).ToList();
        return pins is not null && good.Count == pins.Count ? pins : good;
    }

    /// <summary>The list with one more pin. The same list when it is full, has the target already or the target may not be launched.</summary>
    internal static IReadOnlyList<QuickSearchPin> Add(IReadOnlyList<QuickSearchPin> pins, string name, string target)
    {
        if (pins.Count >= Max || pins.Any(pin => Same(pin, target)) || !Pinnable(target)) return pins;
        return [.. pins, new(name.Length <= MaxName ? name : name[..MaxName], target)];
    }

    internal static IReadOnlyList<QuickSearchPin> Remove(IReadOnlyList<QuickSearchPin> pins, string target) =>
        [.. pins.Where(pin => !Same(pin, target))];

    /// <summary>What a pin of an app holds: its entry in Windows' app folder, which is how Quick Search itself starts it.</summary>
    internal static string? TargetOf(InstalledApp app) =>
        InstalledApp.IsShellTarget(InstalledApp.ShellPrefix + app.Id) ? InstalledApp.ShellPrefix + app.Id
        : app.PinTarget is { } target && Pinnable(target) ? target : null;

    /// <summary>What may stand on the shelf: it may be launched, and it is not one of the dock's own groups, spacers or workspaces.</summary>
    internal static bool Pinnable(string? target) => ShortcutPolicy.Allowed(target)
        && !Groups.IsGroupTarget(target) && !DockLayoutKit.IsLayoutItem(target) && !Workspaces.IsWorkspaceTarget(target);

    private static bool Same(QuickSearchPin pin, string target) => pin.Target.Equals(target, StringComparison.OrdinalIgnoreCase);
}
