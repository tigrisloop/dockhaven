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

    private void SetFullScreenDecorationsPaused(bool paused)
    {
        if (_fullScreenDecorationsPaused == paused) return;
        _fullScreenDecorationsPaused = paused;
        LiveWallpaper.SetFullScreenPaused(paused);
        ApplyDockEffects();
        if (_dockGlassHooked) RefreshDockGlass();
    }

    /// <summary>A locked session or a dark display stops the 25 Hz effect timer and the live glass copy; they start again on unlock. (Raised on a pool thread.)</summary>
    private void SessionPause_Changed() => Dispatcher.BeginInvoke(() =>
    {
        if (_source is null) return;
        ApplyDockEffects();
        if (_dockGlassHooked) RefreshDockGlass();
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

#if DEBUG
    internal static async Task VerifyEffectsOnDockAsync(ApplicationPreferences preferences, Action<bool, string> check)
    {
        var dock = new MainWindow(preferences);
        try
        {
            dock.Show();
            dock.PositionDock();
            dock.Top = SystemParameters.WorkArea.Top + 120;
            dock.UpdateLayout();
            await Task.Delay(200);
            var effects = dock.DockEffects;
            var start = effects.PointToScreen(new Point());
            var end = effects.PointToScreen(new Point(effects.ActualWidth, effects.ActualHeight));
            var area = new Int32Rect((int)start.X, (int)start.Y, (int)(end.X - start.X), (int)(end.Y - start.Y));
            check(dock.IsVisible && area.Width > 20 && area.Height > 10, "real Dockhaven window is visible and the effects layer has screen bounds");
            check((effects.Children.Count > 0) == SystemParameters.ClientAreaAnimation,
                $"real dock respects Windows animations (enabled: {SystemParameters.ClientAreaAnimation})");

            if (!SystemParameters.ClientAreaAnimation)
            {
                dock.ApplyDockEffects(true);
                check(effects.Children.Count > 0, "test-only animation override enabled both effects");
            }
            await Task.Delay(170);
            var sparks = (System.Windows.Controls.Canvas)effects.Children[0];
            var drops = (System.Windows.Controls.Canvas)effects.Children[1];
            var spark = sparks.Children.OfType<System.Windows.Shapes.Ellipse>().First();
            var drop = drops.Children.OfType<System.Windows.Shapes.Rectangle>().First();
            var sparkStart = System.Windows.Controls.Canvas.GetLeft(spark);
            var dropStart = System.Windows.Controls.Canvas.GetTop(drop);
            var first = CapturePixels();
            await Task.Delay(160);
            var second = CapturePixels();
            check(System.Windows.Controls.Canvas.GetLeft(spark) != sparkStart &&
                System.Windows.Controls.Canvas.GetTop(drop) != dropStart &&
                !first.AsSpan().SequenceEqual(second),
                "Rain and Fireworks move in the real dock and captured screen pixels change");

            dock.ApplyDockEffects(false);
            check(effects.Children.Count == 0, "the real dock removes both effects when animations are disabled");

            byte[] CapturePixels()
            {
                var image = ScreenGlass.Capture(area, Colors.Transparent, blur: 0)
                    ?? throw new InvalidOperationException("Could not capture on-screen dock.");
                var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
                image.CopyPixels(pixels, image.PixelWidth * 4, 0);
                return pixels;
            }
        }
        finally { dock.Close(); }
    }
#endif

    internal int DockIconPixels => Math.Clamp((int)Math.Ceiling(50 * _preferences.Current.DockScale
        * (_preferences.Current.Magnify ? _preferences.Current.MagnifyScale : 1) * VisualTreeHelper.GetDpi(this).DpiScaleX), 128, 384);

    private BitmapSource? DockIcon(string path, bool shortcut = false) =>
        CustomDockIcons.Find(_preferences.Current.CustomIcons, path)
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

    private IEnumerable<DockApp> EditableDockApps() => _pinnedApps.Concat(_runningApps);

    private TrackedWindow? FindOtherDesktopWindow(string path) => _windowTracker?.OtherDesktopWindows.FirstOrDefault(window =>
        window.MatchesTarget(path));

    private IReadOnlyList<TrackedWindow> DockWindows(IReadOnlyList<TrackedWindow> visible) =>
        _preferences.Current.CurrentDesktopOnly
            ? visible.Where(window => VirtualDesktops.IsOnCurrent(window.Handle)).ToArray()
            : [.. visible, .. _windowTracker?.OtherDesktopWindows ?? []];


}
