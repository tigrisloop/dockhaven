using System.Windows;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

public partial class SettingsWindow
{
    private WallpaperLibraryPanel? _wallpaperPanel;

    private void InitWallpaperLibrary()
    {
        _wallpaperPanel = new WallpaperLibraryPanel(this, CommitWallpaper, () => _preferences.Current);
        WallpaperLibraryHost.Children.Add(_wallpaperPanel);
    }

    /// <summary>
    /// Library choices take effect at once (like the look does), without Apply: the switch and the main display's file are
    /// saved, and what is saved is also what this window counts as applied, so nothing shows up as an unapplied edit.
    /// </summary>
    private bool CommitWallpaper(Func<DockSettings, DockSettings> change)
    {
        var after = change(_preferences.Current);
        // Saved first: only a saved change counts as applied, so a failed write leaves the window as it was.
        if (_preferences.Save(after) is { } error)
        {
            ShowResult(UiText.LocalizeError(error), error: true);
            return false;
        }
        var wasInitializing = _initializing;
        _initializing = true;
        LiveWallpaperToggle.IsChecked = after.LiveWallpaper;
        ShowWallpaperName(after.LiveWallpaperPath);
        _initializing = wasInitializing;
        _applied = _applied with { LiveWallpaper = after.LiveWallpaper, LiveWallpaperPath = after.LiveWallpaperPath };
        _pendingWallpaper = null;
        UpdateApplyState();
        return true;
    }

    private void WallpaperPage_DragOver(object sender, DragEventArgs e) => _wallpaperPanel?.DragOverPage(e);
    private void WallpaperPage_Drop(object sender, DragEventArgs e) => _wallpaperPanel?.DropOnPage(e);
}
