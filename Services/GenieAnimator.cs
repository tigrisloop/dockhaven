using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace Dockhaven.Services;

/// <summary>
/// The "genie" effect for windows opened from or minimized into the dock.
/// Windows cannot warp another process's window, so the effect is staged: the window's image is
/// captured with PrintWindow, the real window is made fully transparent (layered alpha 0) while it
/// restores or minimizes, and the image is drawn on a GPU-composited overlay as a textured mesh that
/// pours out of / into the dock tile. The real window is made opaque again as soon as the effect ends.
/// </summary>
public sealed class GenieAnimator : IDisposable
{
    // A fine grid keeps the per-triangle (affine) texture mapping from shearing the content.
    private const int Rows = 96;
    private const int Columns = 24;
    /// <summary>How long the genie effect takes (the dock menu offers fast, normal and slow).</summary>
    public static int DurationMilliseconds { get; set; } = 480;

    /// <summary>The effect a window opens with and closes with (see <see cref="WindowEffects"/>); Genie is the original.</summary>
    public static string OpenStyle { get; set; } = WindowEffects.Genie;
    public static string CloseStyle { get; set; } = WindowEffects.Genie;
    private string _style = WindowEffects.Genie;

    /// <summary>The style of the animation that is playing, or played last.</summary>
    internal string PlayedStyle => _style;

    /// <summary>The speed and the two styles of the settings, for the full dock and the compact docks alike (called whenever settings are loaded or saved).</summary>
    internal static void Use(Models.DockSettings settings)
    {
        DurationMilliseconds = settings.GenieMilliseconds;
        OpenStyle = WindowEffects.Clean(settings.OpenAnimation);
        CloseStyle = WindowEffects.Clean(settings.CloseAnimationStyle);
    }

    private static TimeSpan EffectDuration => TimeSpan.FromMilliseconds(Math.Clamp(DurationMilliseconds, 150, 1500));
    private static readonly TimeSpan LaunchWindow = TimeSpan.FromSeconds(8);

    private readonly Dictionary<nint, int> _hiddenWindows = [];
    // Image taken when a window was minimized, reused to start its restore instantly.
    private const int MaxTextureSide = 1600;
    private readonly Dictionary<nint, (BitmapSource Image, NativeRect Frame)> _snapshots = [];
    private readonly List<nint> _snapshotOrder = [];
    private Window? _overlay;
    private nint _overlayHandle;
    private Viewport3D? _viewport;
    private OrthographicCamera? _camera;
    private MeshGeometry3D? _mesh;
    private ModelVisual3D? _visual;
    private Rect _fromRect;
    private Rect _iconRect;
    private WindowEffects.Side _side;
    private bool _disposed;

    private string? _pendingLaunchPath;
    private Rect _pendingLaunchIcon;
    private DateTime _pendingLaunchUntil;
    private nint _showHook;
    private WinEventDelegate? _hookProc;
    private DispatcherTimer? _launchTimer;
    private (nint Window, Rect Icon)? _captionPress;
    private Task<(BitmapSource? Image, NativeRect Frame)>? _captionCapture;
    private DispatcherTimer? _captionTimer;
    private long _captionDeadline;

    public bool IsBusy { get; private set; }
    internal string CaptionCheckState { get; private set; } = "none";

    /// <summary>Restores a minimized window, pouring it out of the dock tile.</summary>
    public bool TryRestore(nint window, Rect iconPixels, Func<nint, bool> activate)
    {
        if (_disposed || IsBusy || !IsWindow(window) || !IsIconic(window)) return false;
        if (!TryHide(window, out var originalStyle)) return false;
        IsBusy = true;
        if (!activate(window))
        {
            Reveal(window, originalStyle);
            IsBusy = false;
            return false;
        }

        _ = RunOpenAsync(window, iconPixels, originalStyle);
        return true;
    }

    /// <summary>Minimizes a visible window, sucking it into the dock tile.</summary>
    public bool TryMinimize(nint window, Rect iconPixels)
    {
        if (_disposed || IsBusy || !IsWindow(window) || IsIconic(window) || !IsWindowVisible(window)) return false;
        var image = Capture(window, out var frame);
        if (image is null) return false;
        RememberSnapshot(window, image, frame);
        IsBusy = true;
        _ = RunMinimizeAsync(window, image, frame, iconPixels);
        return true;
    }

    /// <summary>
    /// Closes a window the program asked for and, once it is really gone, plays it shrinking into its dock tile. The picture is taken
    /// before the close is sent; the overlay is shown only after the window has disappeared, so a "Save changes?" question the program
    /// puts up is never covered (then nothing is animated). Returns false when it did not send the close, so the caller can.
    /// </summary>
    public bool TryClose(nint window, Rect iconPixels)
    {
        if (_disposed || IsBusy || !IsWindow(window) || IsIconic(window) || !IsWindowVisible(window)) return false;
        var image = Capture(window, out var frame);
        if (image is null || !NativeWindowTracker.RequestClose(window)) return false;
        IsBusy = true;
        _ = RunCloseAsync(window, image, frame, iconPixels);
        return true;
    }

    private async Task RunCloseAsync(nint window, BitmapSource image, NativeRect frame, Rect iconPixels)
    {
        _style = WindowEffects.Clean(CloseStyle);
        try
        {
            var gone = false;
            for (var i = 0; i < 24 && !gone; i++)
            {
                await Task.Delay(30);
                gone = !IsWindow(window) || !IsWindowVisible(window);
            }
            if (!gone || _disposed) return;     // a question was asked, or the program ignored the request: no effect
            Prepare(window, image, frame, iconPixels);
            UpdateMesh(0);
            ShowOverlay();
            await NextFrameAsync();
            await AnimateAsync(0, 1);
        }
        finally
        {
            HideOverlay();
            IsBusy = false;
        }
    }

    private void RememberSnapshot(nint window, BitmapSource image, NativeRect frame)
    {
        _snapshots[window] = (image, frame);
        _snapshotOrder.Remove(window);
        _snapshotOrder.Add(window);
        while (_snapshotOrder.Count > 3)
        {
            _snapshots.Remove(_snapshotOrder[0]);
            _snapshotOrder.RemoveAt(0);
        }

    }

    internal void PrepareCaptionMinimize(nint window, Rect icon)
    {
        CancelCaptionMinimize();
        if (_disposed || IsBusy || _captionCapture is { IsCompleted: false } || !IsWindowVisible(window) || IsIconic(window)) return;
        CaptionCheckState = "prepared";
        _captionPress = (window, icon);
        // PrintWindow can wait on the other app while its caption button is pressed.
        _captionCapture = Task.Run(() => (Capture(window, out var frame), frame));
    }

    internal void FinishCaptionMinimize(nint window)
    {
        if (_captionPress?.Window != window) return;
        if (_captionTimer is null)
        {
            _captionTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
            _captionTimer.Tick += CaptionTimerTick;
        }
        CaptionCheckState = "released";
        _captionDeadline = Environment.TickCount64 + 850;
        _captionTimer.Start();
        CaptionTimerTick(this, EventArgs.Empty);
    }

    private void CaptionTimerTick(object? sender, EventArgs e)
    {
        if (_captionPress is not { } press || IsBusy || !IsWindow(press.Window)
            || Environment.TickCount64 > _captionDeadline)
        {
            CancelCaptionMinimize();
            return;
        }
        if (!IsIconic(press.Window) || _captionCapture is not { IsCompleted: true } capture) return;
        CancelCaptionMinimize();
        if (!capture.IsCompletedSuccessfully || capture.Result is not { Image: { } image, Frame: var frame })
        {
            CaptionCheckState = "snapshot unavailable";
            return;
        }
        CaptionCheckState = "snapshot ready";
        RememberSnapshot(press.Window, image, frame);
        IsBusy = true;
        _ = RunMinimizeAsync(press.Window, image, frame, press.Icon, alreadyMinimized: true);
    }

    internal void CancelCaptionMinimize()
    {
        _captionTimer?.Stop();
        _captionPress = null;
        if (_captionCapture is { IsCompleted: true }) _captionCapture = null;
    }

    /// <summary>The next app window of <paramref name="executablePath"/> that appears opens with the effect.</summary>
    public void ExpectLaunch(string executablePath, Rect iconPixels)
    {
        if (_disposed) return;
        _pendingLaunchPath = executablePath;
        _pendingLaunchIcon = iconPixels;
        _pendingLaunchUntil = DateTime.UtcNow + LaunchWindow;
        if (_showHook == 0)
        {
            _hookProc ??= OnWindowShown;
            _showHook = SetWinEventHook(EventObjectShow, EventObjectShow, 0, _hookProc, 0, 0,
                WinEventOutOfContext | WinEventSkipOwnProcess);
        }

        _launchTimer ??= new DispatcherTimer { Interval = LaunchWindow };
        _launchTimer.Tick -= LaunchTimer_Tick;
        _launchTimer.Tick += LaunchTimer_Tick;
        _launchTimer.Stop();
        _launchTimer.Start();
    }

    private void LaunchTimer_Tick(object? sender, EventArgs e) => StopWaitingForLaunch();

    private void StopWaitingForLaunch()
    {
        _launchTimer?.Stop();
        _pendingLaunchPath = null;
        if (_showHook != 0)
        {
            UnhookWinEvent(_showHook);
            _showHook = 0;
        }
    }

    private void OnWindowShown(nint hook, uint eventType, nint window, int objectId, int childId, uint thread, uint time)
    {
        if (objectId != 0 || window == 0 || _pendingLaunchPath is null) return;
        if (DateTime.UtcNow > _pendingLaunchUntil)
        {
            StopWaitingForLaunch();
            return;
        }

        if (GetAncestor(window, GaRoot) != window || GetWindow(window, GwOwner) != 0 || !IsWindowVisible(window)) return;
        if ((GetWindowLong(window, GwlExStyle) & WsExToolWindow) != 0) return;
        if (!GetWindowRect(window, out var rect) || rect.Right - rect.Left < 240 || rect.Bottom - rect.Top < 160) return;
        if (!string.Equals(NativeWindowTracker.ExecutablePathOf(window), _pendingLaunchPath, StringComparison.OrdinalIgnoreCase)) return;

        var icon = _pendingLaunchIcon;
        StopWaitingForLaunch();
        if (IsBusy || IsIconic(window) || !TryHide(window, out var originalStyle)) return;
        IsBusy = true;
        _ = RunOpenAsync(window, icon, originalStyle);
    }

    private async Task RunOpenAsync(nint window, Rect iconPixels, int originalStyle)
    {
        _style = WindowEffects.Clean(OpenStyle);
        try
        {
            // The window is invisible but restored; give it a moment to paint before capturing.
            BitmapSource? image = null;
            NativeRect frame = default;
            if (_snapshots.Remove(window, out var snapshot))
            {
                _snapshotOrder.Remove(window);
                // Only valid when the window comes back where it was.
                if (DwmGetWindowAttribute(window, DwmwaExtendedFrameBounds, out var current, Marshal.SizeOf<NativeRect>()) == 0
                    && current.Left == snapshot.Frame.Left && current.Top == snapshot.Frame.Top
                    && current.Right == snapshot.Frame.Right && current.Bottom == snapshot.Frame.Bottom)
                {
                    image = snapshot.Image;
                    frame = snapshot.Frame;
                }
            }

            for (var attempt = 0; attempt < 8 && image is null; attempt++)
            {
                await Task.Delay(attempt == 0 ? 35 : 45);
                if (!IsWindow(window) || IsIconic(window)) return;
                image = Capture(window, out frame);
            }

            if (image is null) return;
            Prepare(window, image, frame, iconPixels);
            UpdateMesh(1);
            ShowOverlay();
            await AnimateAsync(1, 0);
            // Real window back first, then drop the overlay that shows the identical image.
            Reveal(window, originalStyle);
            await NextFrameAsync();
            await Task.Delay(16);
        }
        finally
        {
            Reveal(window, originalStyle);
            HideOverlay();
            IsBusy = false;
        }
    }

    private async Task RunMinimizeAsync(nint window, BitmapSource image, NativeRect frame, Rect iconPixels, bool alreadyMinimized = false)
    {
        _style = WindowEffects.Clean(CloseStyle);
        var hidden = false;
        var originalStyle = 0;
        try
        {
            Prepare(window, image, frame, iconPixels);
            UpdateMesh(0);
            ShowOverlay();
            // The overlay is freshly created; let it put its first frame on screen before the real
            // window disappears, so nothing flickers.
            if (!alreadyMinimized)
            {
                await NextFrameAsync();
                await NextFrameAsync();
                await NextFrameAsync();
                await Task.Delay(15);
                hidden = TryHide(window, out originalStyle);
                ShowWindowAsync(window, SwMinimize);
            }
            await AnimateAsync(0, 1);
        }
        finally
        {
            HideOverlay();
            for (var i = 0; i < 20 && IsWindow(window) && !IsIconic(window); i++)
            {
                await Task.Delay(25);
            }

            if (hidden) Reveal(window, originalStyle);
            IsBusy = false;
        }
    }

    private Task AnimateAsync(double from, double to)
    {
        var completion = new TaskCompletionSource();
        var clock = Stopwatch.StartNew();
        EventHandler? handler = null;
        handler = (_, _) =>
        {
            var t = Math.Min(1, clock.Elapsed / EffectDuration);
            UpdateMesh(from + (to - from) * t);
            if (t >= 1)
            {
                CompositionTarget.Rendering -= handler;
                completion.TrySetResult();
            }
        };
        CompositionTarget.Rendering += handler;
        return completion.Task;
    }

    private static Task NextFrameAsync()
    {
        var completion = new TaskCompletionSource();
        EventHandler? handler = null;
        handler = (_, _) =>
        {
            CompositionTarget.Rendering -= handler;
            completion.TrySetResult();
        };
        CompositionTarget.Rendering += handler;
        return completion.Task;
    }

    /// <summary>
    /// Shape at progress <paramref name="p"/>: 0 = the window itself, 1 = inside the dock tile.
    /// First the lower edge bends toward the tile (an S-curve), then the image slides down the curve.
    /// </summary>
    private void UpdateMesh(double p)
    {
        if (_mesh is null || _viewport is null) return;
        _mesh.Positions = ShapeAt(_style, p, _fromRect, _iconRect, _side);
        _viewport.Opacity = WindowEffects.OpacityAt(_style, p);
    }

    // The points the picture is cut at, across or down: an even grid for one sheet; for a style in pieces, the two edges of each piece
    // (a hair apart, so the pure shape knows which piece a point belongs to).
    private static double[] Cuts(int pieces, int even)
    {
        if (pieces == 1) return [.. Enumerable.Range(0, even + 1).Select(i => (double)i / even)];
        var cuts = new double[pieces * 2];
        for (var i = 0; i < pieces; i++)
        {
            cuts[i * 2] = (double)i / pieces;
            cuts[i * 2 + 1] = (double)(i + 1) / pieces - (i == pieces - 1 ? 0 : Seam);
        }
        return cuts;
    }

    private const double Seam = 1e-7;

    private static (double[] U, double[] V) CutsOf(string style)
    {
        if (style == WindowEffects.Origami) return (FoldCuts, FoldCuts); // its diagonal creases run through the grid's corners
        return PieceCuts.TryGetValue(style, out var cuts) ? cuts : (SheetU, SheetV);
    }

    private static readonly double[] SheetU = Cuts(1, Columns), SheetV = Cuts(1, Rows), FoldCuts = Cuts(1, 24);

    // Slats, strips and shards only need their corners. Made once: the shape is asked for on every frame.
    private static readonly Dictionary<string, (double[] U, double[] V)> PieceCuts = WindowEffects.All
        .Where(style => WindowEffects.PiecesOf(style) != (1, 1))
        .ToDictionary(style => style, style => (Cuts(WindowEffects.PiecesOf(style).Across, 1), Cuts(WindowEffects.PiecesOf(style).Down, 1)));

    /// <summary>The flat picture as a grid of triangles for <paramref name="style"/>; no triangle spans the gap between two pieces.</summary>
    internal static MeshGeometry3D NewMesh(string style)
    {
        var (u, v) = CutsOf(style);
        var textureCoordinates = new PointCollection(u.Length * v.Length);
        var indices = new Int32Collection((u.Length - 1) * (v.Length - 1) * 6);
        for (var row = 0; row < v.Length; row++)
            for (var column = 0; column < u.Length; column++)
            {
                textureCoordinates.Add(new Point(u[column], v[row]));
                if (row == v.Length - 1 || column == u.Length - 1) continue;
                if (u[column + 1] - u[column] < 2 * Seam || v[row + 1] - v[row] < 2 * Seam) continue;
                var a = row * u.Length + column;
                var below = a + u.Length;
                // Origami's creases run the other way in two quarters, so those cells are split along the other diagonal.
                if (style == WindowEffects.Origami && u[column] < 0.5 != v[row] < 0.5)
                {
                    indices.Add(a); indices.Add(below); indices.Add(below + 1);
                    indices.Add(a); indices.Add(below + 1); indices.Add(a + 1);
                    continue;
                }
                indices.Add(a); indices.Add(below); indices.Add(a + 1);
                indices.Add(a + 1); indices.Add(below); indices.Add(below + 1);
            }

        return new MeshGeometry3D { TextureCoordinates = textureCoordinates, TriangleIndices = indices };
    }

    /// <summary>Where the mesh of <see cref="NewMesh"/> is at progress <paramref name="p"/> (screen y runs down, the 3D world's up).</summary>
    internal static Point3DCollection ShapeAt(string style, double p, Rect from, Rect icon, WindowEffects.Side side)
    {
        var (u, v) = CutsOf(style);
        var points = new Point3DCollection(u.Length * v.Length);
        var genie = style == WindowEffects.Genie;
        foreach (var down in v)
            foreach (var across in u)
            {
                if (genie) // the usual style goes straight to its shape, as cheaply as before there were others
                {
                    var pour = WindowEffects.GeniePoint(p, from, icon, across, down, side);
                    points.Add(new Point3D(pour.X, -pour.Y, 0));
                    continue;
                }
                var at = WindowEffects.PointAt(style, p, from, icon, across, down, side);
                points.Add(new Point3D(at.X, -at.Y, at.Z));
            }

        points.Freeze();
        return points;
    }

    /// <summary>The model: the picture on both faces, the back one a little darker so folds and turns read.</summary>
    internal static Model3DGroup Scene(MeshGeometry3D mesh, Brush picture)
    {
        var group = new Model3DGroup();
        group.Children.Add(new AmbientLight(Colors.White));
        group.Children.Add(new GeometryModel3D(mesh, new DiffuseMaterial(picture))
        {
            BackMaterial = new DiffuseMaterial(picture) { AmbientColor = Color.FromRgb(0xB4, 0xB4, 0xB4) }
        });
        return group;
    }

    private void Prepare(nint window, BitmapSource image, NativeRect frame, Rect iconPixels)
    {
        EnsureOverlay();
        var monitorInfo = new MonitorInfo { cbSize = (uint)Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(MonitorFromWindow(window, MonitorDefaultToNearest), ref monitorInfo);
        var monitor = monitorInfo.rcMonitor;
        SetWindowPos(_overlayHandle, HwndTopmost, monitor.Left, monitor.Top,
            monitor.Right - monitor.Left, monitor.Bottom - monitor.Top, SwpNoActivate);
        var dpi = GetDpiForWindow(_overlayHandle);
        var scale = (dpi == 0 ? 96 : dpi) / 96d;
        var width = (monitor.Right - monitor.Left) / scale;
        var height = (monitor.Bottom - monitor.Top) / scale;
        _camera!.Width = width;
        _camera.Position = new Point3D(width / 2, -height / 2, 10);
        _fromRect = new Rect((frame.Left - monitor.Left) / scale, (frame.Top - monitor.Top) / scale,
            (frame.Right - frame.Left) / scale, (frame.Bottom - frame.Top) / scale);
        _iconRect = new Rect((iconPixels.Left - monitor.Left) / scale, (iconPixels.Top - monitor.Top) / scale,
            iconPixels.Width / scale, iconPixels.Height / scale);
        _side = WindowEffects.SideOf(_iconRect, new Rect(0, 0, width, height));
        _mesh = NewMesh(_style);
        _visual!.Content = Scene(_mesh, new ImageBrush(image));
    }

    private void ShowOverlay()
    {
        if (_overlayHandle == 0) return;
        SetWindowPos(_overlayHandle, HwndTopmost, 0, 0, 0, 0, SwpNoActivate | SwpNoMove | SwpNoSize | SwpShowWindow);
    }

    private void HideOverlay()
    {
        if (_overlayHandle == 0) return;
        SetWindowPos(_overlayHandle, 0, 0, 0, 0, 0, SwpNoActivate | SwpNoMove | SwpNoSize | SwpNoZOrder | SwpHideWindow);
        // Destroy the overlay between effects: WPF keeps a full-screen 3D surface's graphics memory
        // (hundreds of MB) for as long as the window exists. Recreating it costs a few milliseconds.
        var overlay = _overlay;
        _overlay = null;
        _overlayHandle = 0;
        _viewport = null;
        _camera = null;
        _mesh = null;
        _visual = null;
        overlay?.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => overlay.Close());
        // Hand the texture and render surfaces back right away instead of whenever the GC next runs.
        overlay?.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        });
    }

    private void EnsureOverlay()
    {
        if (_overlay is not null) return;
        _camera = new OrthographicCamera
        {
            LookDirection = new Vector3D(0, 0, -1),
            UpDirection = new Vector3D(0, 1, 0),
            NearPlaneDistance = 0.1,
            FarPlaneDistance = 100
        };
        _viewport = new Viewport3D { Camera = _camera, IsHitTestVisible = false };
        _visual = new ModelVisual3D();
        _viewport.Children.Add(_visual);
        RenderOptions.SetBitmapScalingMode(_viewport, BitmapScalingMode.Linear);
        // No multisampling: an MSAA full-screen 3D surface is costly on integrated GPUs; the dense mesh
        // and the short duration keep the edges looking clean.
        RenderOptions.SetEdgeMode(_viewport, EdgeMode.Aliased);

        // Not a layered window: the client area is composited by DWM with per-pixel alpha
        // (frame extended over the whole window), which stays on the GPU even at full-screen size.
        _overlay = new Window
        {
            Title = "Dockhaven Genie",
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = false,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            ShowActivated = false,
            Focusable = false,
            Topmost = true,
            Left = -32000,
            Top = -32000,
            Width = 1,
            Height = 1,
            Content = _viewport
        };
        _overlay.SourceInitialized += (_, _) =>
        {
            var source = (HwndSource)PresentationSource.FromVisual(_overlay);
            source.CompositionTarget.BackgroundColor = Colors.Transparent;
            var handle = source.Handle;
            SetWindowLong(handle, GwlExStyle, GetWindowLong(handle, GwlExStyle)
                | WsExToolWindow | WsExNoActivate | WsExTransparent);
            var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(handle, ref margins);
            var noRounding = 1;
            DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, ref noRounding, sizeof(int));
            var noBorder = unchecked((int)0xFFFFFFFE);
            DwmSetWindowAttribute(handle, DwmwaBorderColor, ref noBorder, sizeof(int));
            var noTransitions = 1;
            DwmSetWindowAttribute(handle, DwmwaTransitionsForceDisabled, ref noTransitions, sizeof(int));
        };
        _overlay.Show();
        _overlayHandle = new WindowInteropHelper(_overlay).Handle;
        SetWindowPos(_overlayHandle, 0, 0, 0, 0, 0, SwpNoActivate | SwpNoMove | SwpNoSize | SwpNoZOrder | SwpHideWindow);
    }

    private bool TryHide(nint window, out int originalStyle)
    {
        originalStyle = GetWindowLong(window, GwlExStyle);
        if (_disposed) return false; // an animation that wakes up after Dispose must not hide a window nobody will give back
        // Windows that are already layered manage their own alpha; leave them alone.
        if (originalStyle == 0 || (originalStyle & WsExLayered) != 0) return false;
        SetWindowLong(window, GwlExStyle, originalStyle | WsExLayered);
        if ((GetWindowLong(window, GwlExStyle) & WsExLayered) == 0) return false;
        if (!SetLayeredWindowAttributes(window, 0, 0, LwaAlpha))
        {
            SetWindowLong(window, GwlExStyle, originalStyle);
            return false;
        }

        _hiddenWindows[window] = originalStyle;
        GenieRecovery.Write(_hiddenWindows); // if Dockhaven dies now, the next start gives the window back
        return true;
    }

    private void Reveal(nint window, int originalStyle)
    {
        if (!_hiddenWindows.Remove(window)) return;
        GenieRecovery.Write(_hiddenWindows);
        if (!IsWindow(window)) return;
        SetLayeredWindowAttributes(window, 0, 255, LwaAlpha);
        SetWindowLong(window, GwlExStyle, originalStyle);
        RedrawWindow(window, 0, 0, RdwErase | RdwInvalidate | RdwFrame | RdwAllChildren);
    }

    /// <summary>Captures the visible frame of a window (no invisible resize borders) as an opaque bitmap.</summary>
    private static BitmapSource? Capture(nint window, out NativeRect frame)
    {
        frame = default;
        if (!GetWindowRect(window, out var bounds)) return null;
        if (DwmGetWindowAttribute(window, DwmwaExtendedFrameBounds, out frame, Marshal.SizeOf<NativeRect>()) != 0)
        {
            frame = bounds;
        }

        var width = bounds.Right - bounds.Left;
        var height = bounds.Bottom - bounds.Top;
        if (width <= 0 || height <= 0 || width > 16384 || height > 16384) return null;
        var offsetX = Math.Clamp(frame.Left - bounds.Left, 0, width);
        var offsetY = Math.Clamp(frame.Top - bounds.Top, 0, height);
        var frameWidth = Math.Min(frame.Right - frame.Left, width - offsetX);
        var frameHeight = Math.Min(frame.Bottom - frame.Top, height - offsetY);
        if (frameWidth <= 8 || frameHeight <= 8) return null;
        frame = new NativeRect(bounds.Left + offsetX, bounds.Top + offsetY,
            bounds.Left + offsetX + frameWidth, bounds.Top + offsetY + frameHeight);

        var screenDc = GetDC(0);
        var memoryDc = CreateCompatibleDC(screenDc);
        var info = new BitmapInfoHeader
        {
            biSize = 40,
            biWidth = width,
            biHeight = -height,
            biPlanes = 1,
            biBitCount = 32
        };
        var dib = CreateDIBSection(screenDc, ref info, 0, out var bits, 0, 0);
        var previous = dib != 0 ? SelectObject(memoryDc, dib) : 0;
        try
        {
            if (dib == 0 || bits == 0 || !PrintWindow(window, memoryDc, PwRenderFullContent)) return null;
            GdiFlush();
            var pixels = new int[frameWidth * frameHeight];
            for (var row = 0; row < frameHeight; row++)
            {
                Marshal.Copy(bits + ((offsetY + row) * width + offsetX) * 4, pixels, row * frameWidth, frameWidth);
            }

            var samples = 0;
            var painted = 0;
            for (var i = 0; i < pixels.Length; i++)
            {
                pixels[i] |= unchecked((int)0xFF000000);
                if (i % 97 == 0)
                {
                    samples++;
                    if ((pixels[i] & 0xFFFFFF) != 0) painted++;
                }
            }

            // Nothing painted yet (all black): let the caller retry.
            if (painted * 50 < samples) return null;
            if (!IsZoomed(window))
            {
                var dpi = GetDpiForWindow(window);
                RoundCorners(pixels, frameWidth, frameHeight, (int)Math.Round(8 * (dpi == 0 ? 96 : dpi) / 96d));
            }

            BitmapSource bitmap = BitmapSource.Create(frameWidth, frameHeight, 96, 96, PixelFormats.Pbgra32, null, pixels, frameWidth * 4);
            // The window is only ever seen bent and moving, so a texture up to MaxTextureSide is plenty;
            // a full 4K-ish window would otherwise hold ~20 MB per copy.
            var shrink = Math.Min(1, MaxTextureSide / (double)Math.Max(frameWidth, frameHeight));
            if (shrink < 0.99)
            {
                var scaled = new TransformedBitmap(bitmap, new ScaleTransform(shrink, shrink));
                var scaledWidth = scaled.PixelWidth;
                var scaledHeight = scaled.PixelHeight;
                var scaledPixels = new int[scaledWidth * scaledHeight];
                scaled.CopyPixels(scaledPixels, scaledWidth * 4, 0);
                bitmap = BitmapSource.Create(scaledWidth, scaledHeight, 96, 96, PixelFormats.Pbgra32, null, scaledPixels, scaledWidth * 4);
            }

            bitmap.Freeze();
            return bitmap;
        }
        finally
        {
            if (previous != 0) SelectObject(memoryDc, previous);
            if (dib != 0) DeleteObject(dib);
            DeleteDC(memoryDc);
            ReleaseDC(0, screenDc);
        }
    }

    private static void RoundCorners(int[] pixels, int width, int height, int radius)
    {
        radius = Math.Min(radius, Math.Min(width, height) / 2);
        for (var y = 0; y < radius; y++)
        {
            for (var x = 0; x < radius; x++)
            {
                var dx = radius - x - 0.5;
                var dy = radius - y - 0.5;
                if (dx * dx + dy * dy <= radius * radius) continue;
                pixels[y * width + x] = 0;
                pixels[y * width + (width - 1 - x)] = 0;
                pixels[(height - 1 - y) * width + x] = 0;
                pixels[(height - 1 - y) * width + (width - 1 - x)] = 0;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopWaitingForLaunch();
        CancelCaptionMinimize();
        foreach (var (window, style) in _hiddenWindows.ToList())
        {
            Reveal(window, style);
        }

        _overlay?.Close();
        _overlay = null;
    }

    private const int GwlExStyle = -20;
    private const int WsExLayered = 0x00080000;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const uint LwaAlpha = 0x2;
    private const uint PwRenderFullContent = 0x2;
    private const int SwMinimize = 6;
    private const uint SwpNoSize = 0x1;
    private const uint SwpNoMove = 0x2;
    private const uint SwpNoZOrder = 0x4;
    private const uint SwpNoActivate = 0x10;
    private const uint SwpShowWindow = 0x40;
    private const uint SwpHideWindow = 0x80;
    private static readonly nint HwndTopmost = new(-1);
    private const uint RdwInvalidate = 0x1;
    private const uint RdwErase = 0x4;
    private const uint RdwAllChildren = 0x80;
    private const uint RdwFrame = 0x400;
    private const int DwmwaExtendedFrameBounds = 9;
    private const int DwmwaTransitionsForceDisabled = 3;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const uint MonitorDefaultToNearest = 2;
    private const uint EventObjectShow = 0x8002;
    private const uint WinEventOutOfContext = 0x0;
    private const uint WinEventSkipOwnProcess = 0x2;
    private const uint GaRoot = 2;
    private const uint GwOwner = 4;

    private delegate void WinEventDelegate(nint hook, uint eventType, nint window, int objectId, int childId, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect(int left, int top, int right, int bottom)
    {
        public int Left = left;
        public int Top = top;
        public int Right = right;
        public int Bottom = bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public uint cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
        // Room for the (unused) colour table of a BITMAPINFO.
        public uint bmiColors;
    }

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(nint window, out NativeRect rect);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint window, int index, int value);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool RedrawWindow(nint window, nint rect, nint region, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PrintWindow(nint window, nint dc, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint eventMin, uint eventMax, nint module, WinEventDelegate callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint gdiObject);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(nint gdiObject);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GdiFlush();
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BitmapInfoHeader info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out NativeRect value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(nint window, ref Margins margins);
}
