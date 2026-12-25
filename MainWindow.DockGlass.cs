using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;

namespace Dockhaven;

/// <summary>
/// The dock as frosted glass. The dock keeps its own strip of the screen, so behind it is the wallpaper: the dock
/// shows that part of the wallpaper, softened (the same picture the desktop cards use), under its own colour made
/// thinner. Nothing is blurred live; the picture is only placed again when the dock changes size or place.
/// Live glass shows what is really behind the dock instead: the desktop, drawn once, and the windows that reach under the dock,
/// drawn again while they change. With nothing but the desktop there, it only looks twice a second whether a window came.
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
    private bool _lensMessageShown;
    private readonly List<ScreenGlass.Layer> _glassLayers = []; // what the live picture shows
    private (LensSettings, Int32Rect, double, bool) _glassState;
    private BitmapSource? _glassFrame;
    private Int32Rect _glassFrameArea; // the part of the screen (in pixels) _glassFrame shows
    private int _glassStamp;
    private long _glassCopiedAt, _glassWait;
    private bool _glassCopying;
    private static readonly TimeSpan GlassCheck = TimeSpan.FromMilliseconds(500), GlassSoon = TimeSpan.FromMilliseconds(100);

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

    /// <summary>Every condition of the live glass in one line, for the self-check: a failure says which one was in the way.</summary>
    internal string LiveDockGlassState => $"surface visible {DockSurface.IsVisible}, standing panel {EdgePanel.StandsOnDock}, hidden {_autoHideController?.IsHidden == true}, "
        + $"own full-screen hide {_ownFullScreenHide}, decorations paused {_fullScreenDecorationsPaused}, session paused {SessionPause.Paused}, glass {_dockGlassOn}/{ThemeManager.CurrentStyle}/{GlassQuality.Effective}, "
        + $"live {_preferences.Current.LiveDockGlass}, video {_preferences.Current.LiveWallpaper}, saver {PowerSaver.Active}, weak {WeakPc.Active}, timer {_liveDockGlass?.IsEnabled}/{_liveDockGlass?.Interval}, "
        + $"copying {_glassCopying}, layers {(_source is not null && DockToScreen() is { } at && PresentationSource.FromVisual(this)?.CompositionTarget is { } target ? ScreenGlass.Behind(_source.Handle, LiveGlassArea(at.Bounds, target.TransformToDevice, true)).Count : -1)}";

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
                _glassState = default; // the desktop behind the dock is new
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
            _liveDockGlass = new DispatcherTimer(DispatcherPriority.Background) { Interval = GlassCheck };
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
        if (_autoHideController is { } controller) controller.FollowForGlass = glass;
        var live = glass && quality == GlassLevel.Full && _preferences.Current.LiveDockGlass && !PowerSaver.Active && !WeakPc.Active
            && !_fullScreenDecorationsPaused && !SessionPause.Paused && DockSurface.IsVisible && !standing;
        if (live)
        {
            // Something about the dock or what is behind it changed: look soon. (Setting the time again puts the look off, so a look that is already near is left alone: the lens must keep up with a dock that is still growing.)
            if (_liveDockGlass!.Interval > GlassSoon || !_liveDockGlass.IsEnabled) _liveDockGlass.Interval = GlassSoon;
            _liveDockGlass.Start();
        }
        else
        {
            _liveDockGlass!.Stop();
            _glassState = default;
            _glassFrame = null;
        }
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
        if (keepLiveFrame) PlaceLiveDockGlass();
        else DockSurface.Background = GlassLook.Dock(toScreen.Matrix);
        DockSurface.BorderBrush = GlassLook.Rim;
        if (before != (GlassLook.DockVeil, GlassLook.WindowBehind)) GlassLook.RaiseDockChanged();
    }

    /// <summary>With a video wallpaper the dock wears a wallpaper-coloured glass only when glass is on, an app is behind it and the effective quality is not Solid (Solid stays opaque).</summary>
    internal static bool UsesWallpaperGlassUnderVideo(bool video, bool glassOn, bool appBehindDock, GlassLevel quality) =>
        video && glassOn && appBehindDock && quality != GlassLevel.Solid;

    private async void RefreshLiveDockGlass()
    {
        if (!CanShowLiveDockGlass)
        {
            if (_showingLiveDockGlass) RefreshDockGlass();
            return;
        }
        if (_glassCopying || _source is null || DockToScreen() is not { } location || !location.Matrix.HasInverse
            || PresentationSource.FromVisual(this)?.CompositionTarget is not { } target) return;

        var lens = (_preferences.Current.GlassLens ?? new LensSettings()).Clean();
        var lensWhy = lens.Enabled ? LensMath.WhyNot(System.Windows.SystemParameters.HighContrast, PowerSaver.Active, GlassQuality.Effective == GlassLevel.Solid, true) : "off";
        var area = LiveGlassArea(location.Bounds, target.TransformToDevice, wholeLength: lensWhy is not null);
        var state = (lens, area, DockSurfaceCornerPixels(target), _maximizedBehindDock);
        var layers = ScreenGlass.Behind(_source.Handle, area);
        var same = _showingLiveDockGlass && _glassState == state && _glassLayers.SequenceEqual(layers);
        // Only the desktop is behind the dock (the usual case): the picture stands, and this look cost next to nothing. The desktop is
        // still drawn again once a minute, for a wallpaper that changed without Windows saying so.
        var wait = layers is [{ Desktop: true }] ? 60_000 : _glassWait;
        _liveDockGlass!.Interval = TimeSpan.FromMilliseconds(Math.Clamp(wait, GlassSoon.TotalMilliseconds, GlassCheck.TotalMilliseconds));
        if (same && Environment.TickCount64 - _glassCopiedAt < wait) return;

        _glassCopying = true;
        var started = Environment.TickCount64;
        BitmapSource? sharp;
        int stamp;
        try
        {
            var known = same ? _glassStamp : 0;
            // Not in efficiency mode: the person watches this picture follow what is behind the dock.
            (sharp, stamp) = await Task.Run(() => ScreenGlass.Copy(layers, area, known));
        }
        finally
        {
            _glassCopying = false;
        }
        if (_dockGlassClosed || _liveDockGlass is not { IsEnabled: true } || !CanShowLiveDockGlass) return; // hidden, locked or switched off meanwhile
        _glassCopiedAt = Environment.TickCount64;
        // Windows behind the dock are drawn again soon while they change, ever more slowly while they stand still, and never so often
        // that copying takes more than a small part of the time.
        _glassWait = same && stamp == _glassStamp ? Math.Min(3000, _glassWait * 2) : Math.Clamp((_glassCopiedAt - started) * 12, 150, 1000);
        if (stamp == 0)
        {
            _glassState = default;
            _liveDockGlass.Interval = TimeSpan.FromSeconds(5); // Windows gave no picture: the wallpaper glass stands in
            if (_showingLiveDockGlass)
            {
                _showingLiveDockGlass = false;
                RefreshDockGlass();
            }
            return;
        }
        if (sharp is null) return; // the same picture as before

        var frame = lens.Enabled && lensWhy is null ? GlassLens.Render(sharp, lens, state.Item3, _maximizedBehindDock) : null;
        if (frame is not null) _lensMessageShown = false;
        else if (lens.Enabled && !_lensMessageShown)
        {
            _lensMessageShown = true;
            Widgets.Ui.ShowHud("IconApps", UiText.Get(lensWhy ?? "LensNoCapture"));
        }
        frame ??= ScreenGlass.Capture(sharp, Color.FromArgb(_maximizedBehindDock ? (byte)0x98 : (byte)0x55, 12, 12, 19));
        if (frame is null)
        {
            _glassState = default;
            return;
        }

        _glassState = state;
        _glassStamp = stamp;
        _glassLayers.Clear();
        _glassLayers.AddRange(layers);
        _glassFrame = frame;
        _glassFrameArea = area;
        if (!_showingLiveDockGlass)
        {
            DockSurface.BorderBrush = GlassLook.Rim;
            GlassLook.Tiles(Resources, true);
        }
        _showingLiveDockGlass = true;
        PlaceLiveDockGlass();
    }

    /// <summary>Puts the live picture behind the dock where the dock is now: no new picture is needed when the dock grows or moves along its edge.</summary>
    private void PlaceLiveDockGlass()
    {
        if (_glassFrame is null || DockToScreen() is not { } location || !location.Matrix.HasInverse
            || PresentationSource.FromVisual(this)?.CompositionTarget is not { } target) return;
        var viewport = new Rect(_glassFrameArea.X, _glassFrameArea.Y, _glassFrameArea.Width, _glassFrameArea.Height);
        viewport.Transform(target.TransformFromDevice);
        var screenToDock = location.Matrix;
        screenToDock.Invert();
        var brush = new ImageBrush(_glassFrame)
        {
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = viewport,
            Stretch = Stretch.Fill,
            Transform = new MatrixTransform(screenToDock)
        };
        brush.Freeze();
        DockSurface.Background = brush;
    }

    /// <summary>
    /// The part of the screen (in pixels) the live picture shows. The whole length of the dock's window, so the dock can grow and shrink inside one
    /// picture (<paramref name="wholeLength"/>), or the dock alone for the lens, which bends the picture at the dock's own edge.
    /// </summary>
    private Int32Rect LiveGlassArea(Rect dock, Matrix toDevice, bool wholeLength)
    {
        dock.Transform(toDevice);
        var left = (int)Math.Floor(dock.Left);
        var top = (int)Math.Floor(dock.Top);
        var area = new Int32Rect(left, top, (int)Math.Ceiling(dock.Right) - left, (int)Math.Ceiling(dock.Bottom) - top);
        var window = Displays.Bounds(_source!.Handle);
        if (!wholeLength || !ScreenGlass.Meet(window, area)) return area;
        return DockGeometry.Vertical ? new(area.X, window.Y, area.Width, window.Height) : new(window.X, area.Y, window.Width, area.Height);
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
