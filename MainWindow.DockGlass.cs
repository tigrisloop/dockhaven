using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;

namespace Dockhaven;

/// <summary>
/// The dock as frosted glass. The dock keeps its own strip of the screen, so behind it is the wallpaper: the dock
/// shows that part of the wallpaper, softened (the same picture the desktop cards use), under its own colour made
/// thinner. Nothing is blurred live; the picture is only placed again when the dock changes size or place. With
/// auto-hide a window can be behind the dock: it then shows the wallpaper's colours, as a tint, not that window.
/// </summary>
public partial class MainWindow
{
    private bool _dockGlassHooked;
    private bool _dockGlassClosed;
    private bool _dockGlassOn;
    private DispatcherTimer? _dockGlassWallpaper;
    private DispatcherTimer? _liveDockGlass;
    private bool _showingLiveDockGlass;
    internal bool HasLiveDockGlassFrame => _showingLiveDockGlass;
    private bool _dockExcludedFromCapture;
    private ScreenshotKeys? _screenshotKeys;
    private DispatcherTimer? _screenshotWindow;
    private long _screenshotUntil;
    private bool _lensMessageShown;
    private byte[]? _lensPixels, _scratchPixels;
    private (LensSettings, Int32Rect, Matrix, double, bool) _glassState;

    private double DockSurfaceCornerPixels(System.Windows.Media.CompositionTarget target) => DockSurface.CornerRadius.TopLeft * target.TransformToDevice.M11;
    private bool _maximizedBehindDock;
    private bool _appBehindDock;

    internal void UpdateAdaptiveGlass(nint foreground)
    {
        if (_source is null) return;
        var maximized = WindowPlacement.IsZoomed(foreground)
            && Displays.MonitorFromWindow(foreground, 0) == Displays.MonitorFromWindow(_source.Handle, 0);
        var app = IsAppWindow(foreground) && Displays.MonitorFromWindow(foreground, 0) == Displays.MonitorFromWindow(_source.Handle, 0);
        if (maximized == _maximizedBehindDock && app == _appBehindDock) return;
        _appBehindDock = app;
        _maximizedBehindDock = maximized;
        if (_dockGlassHooked && _dockGlassOn) RefreshDockGlass();
    }

    private bool CanShowLiveDockGlass => DockSurface.IsVisible && !EdgePanel.StandsOnDock
        && !_ownFullScreenHide && _autoHideController?.IsHidden != true;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(nint window, uint affinity);

    /// <summary>
    /// Live glass hides the dock from screen capture so the glass does not photograph itself. A screenshot should show the dock,
    /// so a screenshot key lifts the hiding for a few seconds (the live picture is paused meanwhile).
    /// </summary>
    private void SetLiveGlassCaptureExclusion(bool exclude)
    {
        if (exclude && _screenshotKeys is null)
        {
            _screenshotKeys = new ScreenshotKeys();
            _screenshotKeys.Taken += OnScreenshotKey;
            _screenshotWindow = new DispatcherTimer(DispatcherPriority.Normal) { Interval = ScreenshotKeys.Window };
            _screenshotWindow.Tick += (_, _) =>
            {
                _screenshotWindow.Stop();
                if (!_dockGlassClosed) RefreshDockGlass();
            };
            Closed += (_, _) => { _screenshotWindow.Stop(); _screenshotKeys.Dispose(); };
        }
        // The key hook is only for lifting the capture exclusion, so it exists only while this window can be excluded at all.
        if (_screenshotKeys is not null) _screenshotKeys.Armed = exclude && _source is not null;
        if (exclude && Environment.TickCount64 < _screenshotUntil) exclude = false;
        if (_dockExcludedFromCapture == exclude) return;
        if (_source is null || !SetWindowDisplayAffinity(_source.Handle, exclude ? 0x11u : 0u)) return;
        _dockExcludedFromCapture = exclude;
    }

    private void OnScreenshotKey()
    {
        _screenshotUntil = Environment.TickCount64 + (long)ScreenshotKeys.Window.TotalMilliseconds;
        // At once, from the key hook: the picture is taken a moment after the key.
        if (_source is not null && SetWindowDisplayAffinity(_source.Handle, 0)) _dockExcludedFromCapture = false;
        Dispatcher.BeginInvoke(() =>
        {
            _screenshotWindow?.Stop();
            _screenshotWindow?.Start();
        });
    }

    private void ApplyDockGlass()
    {
        if (!_dockGlassHooked)
        {
            _dockGlassHooked = true;
            DockSurface.SizeChanged += (_, _) => RefreshDockGlass();
            DockSurface.IsVisibleChanged += (_, _) => RefreshDockGlass();
            LocationChanged += (_, _) => RefreshDockGlass();
            // These three are static events: a window that closes must let go of them, or it stays alive and its timer keeps running.
            EventHandler materialsChanged = (_, _) => RefreshDockGlass();
            ThemeManager.MaterialsChanged += materialsChanged;
            // Windows writes the new wallpaper a moment after it says the desktop changed.
            _dockGlassWallpaper = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1.6) };
            _dockGlassWallpaper.Tick += (_, _) =>
            {
                _dockGlassWallpaper.Stop();
                WallpaperGlass.Refresh();
                RefreshDockGlass();
            };
            Microsoft.Win32.UserPreferenceChangedEventHandler preferenceChanged = (_, e) =>
            {
                if (e.Category != Microsoft.Win32.UserPreferenceCategory.Desktop) return;
                Dispatcher.BeginInvoke(() =>
                {
                    if (_dockGlassClosed) return;
                    _dockGlassWallpaper.Stop();
                    _dockGlassWallpaper.Start();
                });
            };
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += preferenceChanged;
            Action wallpaperApplied = () =>
            {
                _dockGlassWallpaper.Stop();
                _dockGlassWallpaper.Start();
            };
            WallpaperGallery.Applied += wallpaperApplied;
            _liveDockGlass = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(125) };
            _liveDockGlass.Tick += (_, _) => RefreshLiveDockGlass();
            Closed += (_, _) =>
            {
                _dockGlassClosed = true;
                ThemeManager.MaterialsChanged -= materialsChanged;
                Microsoft.Win32.SystemEvents.UserPreferenceChanged -= preferenceChanged;
                WallpaperGallery.Applied -= wallpaperApplied;
                _dockGlassWallpaper.Stop();
                _liveDockGlass.Stop();
            };
        }
        var current = NativeWindowTracker.GetForegroundApplicationWindow();
        UpdateAdaptiveGlass(current != 0 ? current : _foregroundWindow);
        _dockGlassOn = _preferences.Current.DockGlass;
        RefreshDockGlass();
    }

    /// <summary>
    /// Glass when it is on and the theme is "Cam" (the other themes bring their own colours to the dock: under glass
    /// only their writing changed), the theme's material otherwise. The dock places the
    /// one picture of the screen behind itself, so its growing, shrinking and sliding never draw the glass again.
    /// </summary>
    private void RefreshDockGlass()
    {
        var standing = EdgePanel.StandsOnDock && !_panelOnTopBar;
        var before = (GlassLook.DockVeil, GlassLook.WindowBehind);
        GlassLook.WindowBehind = _autoHideController?.WindowBehind == true;
        var video = _preferences.Current.LiveWallpaper;
        var quality = GlassQuality.Effective;
        var glass = !video && _dockGlassOn && ThemeManager.CurrentStyle == ThemeStyles.Glass && quality != GlassLevel.Solid;
        var live = glass && quality == GlassLevel.Full && _preferences.Current.LiveDockGlass && !PowerSaver.Active
            && !_fullScreenDecorationsPaused && !SessionPause.Paused && DockSurface.IsVisible && !standing;
        SetLiveGlassCaptureExclusion(live);
        _liveDockGlass!.IsEnabled = live;
        if (!live) _glassState = default;
        var keepLiveFrame = live && CanShowLiveDockGlass && _showingLiveDockGlass;
        _showingLiveDockGlass = keepLiveFrame;
        if (glass && WallpaperGlass.Image is null) WallpaperGlass.Refresh();
        if (!glass || WallpaperGlass.Image is null || DockToScreen() is not { } toScreen)
        {
            if (keepLiveFrame) return;
            GlassLook.DockVeil = null;
            GlassLook.Tiles(Resources, false);
            if (before.DockVeil is not null) GlassLook.RaiseDockChanged();
            if (standing) return; // the solid piece the card set up stays
            DockSurface.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "DockMaterial");
            DockSurface.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "DockBorderMaterial");
            if (UsesWallpaperGlassUnderVideo(video, _dockGlassOn, _appBehindDock, quality) && DockToScreen() is { } location && location.Matrix.HasInverse)
            {
                if (WallpaperGlass.Image is null) WallpaperGlass.Refresh();
                var transform = location.Matrix;
                transform.Invert();
                DockSurface.Background = GlassLook.Surface(location.Bounds, location.Bounds,
                    GlassLook.Veil(WallpaperGlass.Light(location.Bounds)), sheen: false, new MatrixTransform(transform)) ?? GlassLook.Frost;
            }
            return;
        }
        var area = toScreen.Bounds;
        GlassLook.DockVeil = GlassLook.Veil(WallpaperGlass.Light(area), strength: _maximizedBehindDock ? 0.90 : 0.65);
        GlassLook.Tiles(Resources, true);
        if (!keepLiveFrame) DockSurface.Background = GlassLook.Dock(toScreen.Matrix);
        DockSurface.BorderBrush = GlassLook.Rim;
        if (before != (GlassLook.DockVeil, GlassLook.WindowBehind)) GlassLook.RaiseDockChanged();
    }

    /// <summary>With a video wallpaper the dock wears a wallpaper-coloured glass only when glass is on, an app is behind it and the effective quality is not Solid (Solid stays opaque).</summary>
    internal static bool UsesWallpaperGlassUnderVideo(bool video, bool glassOn, bool appBehindDock, GlassLevel quality) =>
        video && glassOn && appBehindDock && quality != GlassLevel.Solid;

    private void RefreshLiveDockGlass()
    {
        if (!CanShowLiveDockGlass)
        {
            if (_showingLiveDockGlass) RefreshDockGlass();
            return;
        }
        if (DockToScreen() is not { } location || !location.Matrix.HasInverse
            || PresentationSource.FromVisual(this)?.CompositionTarget is not { } target) return;

        var pixels = location.Bounds;
        pixels.Transform(target.TransformToDevice);
        var left = (int)Math.Floor(pixels.Left);
        var top = (int)Math.Floor(pixels.Top);
        var area = new Int32Rect(left, top, (int)Math.Ceiling(pixels.Right) - left, (int)Math.Ceiling(pixels.Bottom) - top);
        var lens = (_preferences.Current.GlassLens ?? new LensSettings()).Clean();
        var lensWhy = lens.Enabled ? LensMath.WhyNot(System.Windows.SystemParameters.HighContrast, PowerSaver.Active, GlassQuality.Effective == GlassLevel.Solid, true) : "off";
        // One copy of the screen under the dock serves both looks. Nothing behind the dock changed (the usual idle case):
        // keep the picture and spend no CPU or GPU (no blur, no new brush).
        // Without display affinity, SRCCOPY omits layered windows, including the transparent dock.
        var sharp = (_dockExcludedFromCapture ? ScreenGlass.Copy(area, includeLayeredWindows: true) : null)
            ?? ScreenGlass.Copy(area);
        if (sharp is null)
        {
            _glassState = default;
            if (_showingLiveDockGlass)
            {
                _showingLiveDockGlass = false;
                RefreshDockGlass();
            }
            return;
        }

        var radius = DockSurfaceCornerPixels(target);
        var size = sharp.PixelWidth * sharp.PixelHeight * 4;
        var state = (lens, area, location.Matrix, radius, _maximizedBehindDock);
        var fresh = _scratchPixels is { } scratch && scratch.Length == size ? scratch : new byte[size];
        sharp.CopyPixels(fresh, sharp.PixelWidth * 4, 0);
        if (_showingLiveDockGlass && _lensPixels is not null && _glassState == state && _lensPixels.AsSpan().SequenceEqual(fresh))
        {
            _scratchPixels = fresh;
            return;
        }

        var frame = lens.Enabled && lensWhy is null ? GlassLens.Render(sharp, lens, radius, _maximizedBehindDock) : null;
        if (frame is not null) _lensMessageShown = false;
        else if (lens.Enabled && !_lensMessageShown)
        {
            _lensMessageShown = true;
            Widgets.Ui.ShowHud("IconApps", UiText.Get(lensWhy ?? "LensNoCapture"));
        }
        if (frame is null)
        {
            var veil = Color.FromArgb(_maximizedBehindDock ? (byte)0x98 : (byte)0x55, 12, 12, 19);
            frame = ScreenGlass.Capture(sharp, veil);
        }
        if (frame is null)
        {
            _glassState = default;
            return;
        }

        _scratchPixels = _lensPixels;
        _lensPixels = fresh;
        _glassState = state;
        var viewport = new Rect(area.X, area.Y, area.Width, area.Height);
        viewport.Transform(target.TransformFromDevice);
        var screenToDock = location.Matrix;
        screenToDock.Invert();
        var brush = new ImageBrush(frame)
        {
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = viewport,
            Stretch = Stretch.Fill,
            Transform = new MatrixTransform(screenToDock)
        };
        brush.Freeze();
        if (!_showingLiveDockGlass)
        {
            DockSurface.BorderBrush = GlassLook.Rim;
            GlassLook.Tiles(Resources, true);
        }
        DockSurface.Background = brush;
        _showingLiveDockGlass = true;
    }

    /// <summary>
    /// How the dock's surface maps onto the screen (screen units) where it rests, also while it is slid away and on
    /// any edge (the dock is turned for the side and top edges), and the screen area it covers.
    /// </summary>
    private (Matrix Matrix, Rect Bounds)? DockToScreen()
    {
        if (DockSurface.ActualWidth <= 0 || DockSurface.ActualHeight <= 0 || !DockSurface.IsVisible) return null;
        if (PresentationSource.FromVisual(this)?.CompositionTarget is not { } target) return null;
        if (DockSurface.TransformToAncestor(this) is not Transform toWindow) return null;
        // Without the slide of hiding: where the dock rests.
        var matrix = new Matrix(1, 0, 0, 1, -DockSurfaceTranslate.X, -DockSurfaceTranslate.Y);
        matrix.Append(toWindow.Value);
        var origin = target.TransformFromDevice.Transform(PointToScreen(new Point(0, 0)));
        matrix.Translate(origin.X, origin.Y);
        var bounds = new Rect(0, 0, DockSurface.ActualWidth, DockSurface.ActualHeight);
        bounds.Transform(matrix);
        return (matrix, bounds);
    }
}
