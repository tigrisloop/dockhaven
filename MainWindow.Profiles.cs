using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

public partial class MainWindow
{
    /// <summary>Puts a profile's own shortcuts on the dock in place of the current ones (the profile logic saved the old ones first, so nothing is lost).</summary>
    internal void ReplaceShortcuts(IReadOnlyList<DockShortcut> shortcuts)
    {
        foreach (var custom in _pinnedApps.Where(a => a.IsCustomShortcut).ToList()) _pinnedApps.Remove(custom);
        foreach (var shortcut in shortcuts)
        {
            if (!ShortcutPolicy.Allowed(shortcut.Target) || _pinnedApps.Any(a => string.Equals(a.ExecutablePath, shortcut.Target, StringComparison.OrdinalIgnoreCase))) continue;
            _pinnedApps.Add(new DockApp(shortcut.Name, shortcut.Target) { LaunchArguments = null, IsCustomShortcut = true, Icon = DockIcon(shortcut.Target, true) });
        }
        SaveShortcuts();
        if (_windowTracker is not null) UpdateRunningApps(DockWindows(_windowTracker.Snapshot), includesDesktopFilter: true);
        ResizeDockToContent();
        _replacementSession?.RefreshPosition();
    }
}
