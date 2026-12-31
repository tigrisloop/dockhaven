using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

public partial class MainWindow
{
    private IReadOnlyDictionary<string, string>? _appliedCustomIcons;
    private bool _appliedModernIcons, _appliedMacPack = true;
    private AppTheme? _appliedIconTheme;
    private int _appliedIconPixels;
    private bool _currentDesktopOnly = true;
    private bool _fullScreenDecorationsPaused;

    internal bool FullScreenInFront => _fullScreenDecorationsPaused;

    private void SetFullScreenDecorationsPaused(bool paused)
    {
        if (_fullScreenDecorationsPaused == paused) return;
        _fullScreenDecorationsPaused = paused;
        UiWatchdog.FullScreen = paused;
        LiveWallpaper.SetFullScreenPaused(paused);
        ApplyDockEffects();
        if (_dockGlassHooked) RefreshDockGlass();
        if (Application.Current is App app) foreach (var dock in app.Docks) dock.SetFullScreen(paused); // the docks on the other displays
    }

    /// <summary>A locked session or a dark display stops the effect timer and the live glass copy; they start again on unlock. (Raised on a pool thread.)</summary>
    private void SessionPause_Changed() => Dispatcher.BeginInvoke(() =>
    {
        if (_source is null) return;
        if (SessionPause.Paused) _numberKeys?.Reset(); // a lock takes the release of a held digit
        ApplyDockEffects();
        if (_dockGlassHooked) RefreshDockGlass();
        // A window that closed meanwhile was not looked at (DockAutoHideController.QueueCheck), and it sends nothing more.
        if (!SessionPause.Paused) _autoHideController?.CheckWindows();
    });

    private void ApplyDockEffects() => ApplyDockEffects(SystemParameters.ClientAreaAnimation);

    private void ApplyDockEffects(bool windowsAnimations)
    {
        var settings = _preferences.Current;
        DockEffects.SetKind(settings.DockEffect, settings.Animate
            && windowsAnimations && !_fullScreenDecorationsPaused && !SessionPause.Paused && _autoHideController?.IsHidden != true);
    }

    private void SystemParameters_Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.BeginInvoke(() => ApplyDockEffects());
    }

    internal int DockIconPixels => Math.Clamp((int)Math.Ceiling(50 * _preferences.Current.DockScale
        * (_preferences.Current.Magnify ? _preferences.Current.MagnifyScale : 1) * VisualTreeHelper.GetDpi(this).DpiScaleX), 128, 384);

    private BitmapSource? DockIcon(string path, bool shortcut = false) =>
        CustomDockIcons.Find(_preferences.Current.CustomIcons, path, DockIconPixels)
        ?? (_preferences.Current.MacIconPack ? MacIconPack.Find(path, DockIconPixels) : null)
        ?? (_preferences.Current.ModernAppIcons ? BrandIconSet.Render(path) : null)
        ?? (Workspaces.IdOf(path) is { } workspace ? WorkspaceIconFor(workspace)
        : Groups.IdOf(path) is { } group ? GroupIconFor(group)
        : shortcut ? ShortcutIcon(path) : FramedForPack(path, ApplicationIconProvider.GetForFile(path)));

    /// <summary>With the icon pack on, a program's own icon gets the pack's shape; folders and other things stay as they are.</summary>
    private static BitmapSource? FramedForPack(string path, BitmapSource? icon) => MacIconPack.Masked(path, icon);

    private void RefreshCustomIcons()
    {
        var icons = _preferences.Current.CustomIcons;
        var modern = _preferences.Current.ModernAppIcons;
        var pack = _preferences.Current.MacIconPack;
        MacIconPack.Enabled = pack;
        var theme = ThemeManager.CurrentTheme;
        var iconPixels = DockIconPixels;
        var themeChanged = _appliedIconTheme != theme || _appliedIconPixels != iconPixels;
        if (ReferenceEquals(_appliedCustomIcons, icons) && _appliedModernIcons == modern && _appliedMacPack == pack && !themeChanged) return;
        ShowSystemIcon(SystemIcon.Start, StartArtwork, StartTile);
        ShowSystemIcon(SystemIcon.Apps, AppGridArtwork, AppGridTile);
        ShowSystemIcon(SystemIcon.Notifications, NotificationsArtwork, NotificationsTile);
        _appliedIconTheme = theme;
        _appliedIconPixels = iconPixels;
        var previous = _appliedCustomIcons;
        var styleChanged = _appliedModernIcons != modern || _appliedMacPack != pack || themeChanged;
        _appliedCustomIcons = icons;
        _appliedModernIcons = modern;
        _appliedMacPack = pack;
        foreach (var app in _pinnedApps.Concat(_runningApps))
        {
            if (!styleChanged && CustomDockIcons.PathFor(previous, app.ExecutablePath) == CustomDockIcons.PathFor(icons, app.ExecutablePath))
                continue;
            app.Icon = DockIcon(app.ExecutablePath, app.IsCustomShortcut);
        }
    }

    private void ShowSystemIcon(SystemIcon icon, System.Windows.Controls.Image artwork, System.Windows.Controls.Border tile)
    {
        var (picture, classic) = SystemIcons.Resolve(icon, _preferences.Current.CustomIcons, _preferences.Current.MacIconPack, DockIconPixels);
        artwork.Source = picture;
        artwork.SetResourceReference(WidthProperty, classic ? "DockTileSize" : "DockIconSize");
        artwork.SetResourceReference(HeightProperty, classic ? "DockTileSize" : "DockIconSize");
        tile.Visibility = classic ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>An item whose icon could not be read shows Windows' generic one for the moment: ask again.</summary>
    private void RetryStandInIcons()
    {
        foreach (var app in _pinnedApps.Concat(_runningApps).Concat(_recentApps))
            if (ShellHelper.IsStandIn(app.Icon)) app.Icon = DockIcon(app.ExecutablePath, app.IsCustomShortcut);
    }

    private IEnumerable<DockApp> EditableDockApps() => _pinnedApps.Concat(_runningApps);

    private TrackedWindow? FindOtherDesktopWindow(string path) => _windowTracker?.OtherDesktopWindows.FirstOrDefault(window =>
        window.MatchesTarget(path));

    private IReadOnlyList<TrackedWindow> DockWindows(IReadOnlyList<TrackedWindow> visible) =>
        _preferences.Current.CurrentDesktopOnly
            ? visible.Where(window => VirtualDesktops.IsOnCurrent(window.Handle)).ToArray()
            : [.. visible, .. _windowTracker?.OtherDesktopWindows ?? []];


}
