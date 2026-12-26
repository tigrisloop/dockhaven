using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

public partial class MainWindow
{
    /// <summary>A window asks for attention: its dot turns on and its icon hops once. A hidden dock stays as it is.</summary>
    internal void Attention(nint handle)
    {
        if (_windowTracker is null) return;
        _windowTracker.Flagged(handle);
        if (!IsVisible || _autoHideController?.IsHidden == true || _fullScreenDecorationsPaused || SessionPause.Paused) return;
        if (DockWindows(_windowTracker.Snapshot).FirstOrDefault(window => window.Handle == handle) is not { } tracked) return;
        var item = TaskbarFlashWatcher.IconFor(tracked, _pinnedApps, _runningApps, app => app.ExecutablePath, _preferences.Current.AppGroups);
        if (item is null) return;
        var owner = _pinnedApps.Contains(item) ? PinnedApps : RunningApps;
        // The click bounce asks for the animation switch, Windows' own setting and the battery saver itself.
        if (FindVisualChild<Button>(owner.ItemContainerGenerator.ContainerFromItem(item)) is { } button) AnimateActivationFeedback(button);
    }
}
