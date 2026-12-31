using System.Windows;
using System.Windows.Threading;
using Dockhaven.Services.Widgets;

namespace Dockhaven.DesktopWidgets;

/// <summary>
/// Keeps the desktop widgets: opens their windows, saves the layout, finds free spots, snaps them
/// to each other, and pauses the ones an app window fully covers.
/// </summary>
internal sealed class DeskWidgetManager : IDisposable
{
    private readonly DeskLayout _layout = DeskStore.Load();
    private readonly List<DeskWidgetWindow> _windows = [];
    private readonly DispatcherTimer _saveTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer _recreateTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
    // Windows writes the new wallpaper file a moment after it says the desktop changed.
    private readonly DispatcherTimer _wallpaperTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1.5) };
    private IReadOnlyList<Rect> _covers = [];
    private DeskGallery? _gallery;
    private DeskDashboard? _dashboard;
    private string? _dashboardDisplay;
    private bool _disposed;
    private bool _hidden;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

    public DeskWidgetManager()
    {
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            DeskStore.Save(_layout);
        };
        _recreateTimer.Tick += (_, _) =>
        {
            _recreateTimer.Stop();
            Reopen();
        };
        _wallpaperTimer.Tick += (_, _) =>
        {
            _wallpaperTimer.Stop();
            CheckWallpaper();
        };
    }

    private int _glassVersion = -1;

    public bool Glass => _layout.Glass;

    public bool SnapEnabled => _layout.Snap;

    public void SetSnap(bool snap)
    {
        _layout.Snap = snap;
        Save();
    }

    public void SetGlass(bool glass)
    {
        _layout.Glass = glass;
        DeskCardFace.GlassEnabled = glass;
        foreach (var window in _windows) window.RefreshGlass();
        Save();
    }

    private void CheckWallpaper()
    {
        if (_disposed) return;
        WallpaperGlass.Refresh();
        // Compared with what the cards show, not with Refresh's answer: the dock may have read the new picture first.
        if (WallpaperGlass.Version == _glassVersion) return;
        _glassVersion = WallpaperGlass.Version;
        foreach (var window in _windows) window.RefreshGlass();
    }

    private void OnPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category != Microsoft.Win32.UserPreferenceCategory.Desktop) return;
        _wallpaperTimer.Stop();
        _wallpaperTimer.Start();
    }

    private void OnWallpaperChosen()
    {
        _wallpaperTimer.Stop();
        _wallpaperTimer.Start();
    }

    public IReadOnlyList<DeskItem> Items => _layout.Items;

    public void Start()
    {
        if (!_layout.Initialized)
        {
            AddDefaults();
            _layout.Initialized = true;
            Save();
        }
        DeskCardFace.GlassEnabled = _layout.Glass;
        WallpaperGlass.Refresh();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
        Services.WallpaperGallery.Applied += OnWallpaperChosen;
        foreach (var item in _layout.Items.ToList()) Open(item);
    }

    private DeskWidgetWindow? Open(DeskItem item)
    {
        if (DeskCatalog.Find(item.Kind) is not { } kind) return null;
        if (!kind.Sizes.Contains(item.Size)) item.Size = kind.DefaultSize;
        var window = new DeskWidgetWindow(this, item, kind);
        _windows.Add(window);
        window.Show();
        window.RestorePosition();
        KeepOnScreen(window);
        window.SetLive(!_hidden && IsUncovered(window));
        if (_hidden) window.Hide();
        return window;
    }

    public void Add(DeskKind kind, DeskSize size)
    {
        var item = new DeskItem { Kind = kind.Id, Size = size };
        var spot = FindSpot(Desk.Dimensions(size));
        item.X = spot.X;
        item.Y = spot.Y;
        _layout.Items.Add(item);
        Open(item);
        Save();
    }

    /// <summary>Quick Note: one more notes widget near a corner of a display, in front of the apps while it is typed in.</summary>
    public void NewNote(Display display)
    {
        _dashboard?.Close();
        if (!Displays.TryGetAreas(display.Handle, out _, out var work)) return;
        var item = NewNoteItem(new Rect(work.X, work.Y, work.Width, work.Height),
            Displays.MonitorDpi(display, 0) / 96d);
        Open(item)?.TypeInFront();
    }

    internal DeskItem NewNoteItem(Rect work, double dpiScale)
    {
        var item = new DeskItem { Kind = "notes", Size = DeskCatalog.Find("notes")!.DefaultSize, PixelPosition = true };
        var card = Desk.Dimensions(item.Size);
        var spot = NoteSpot(work, new Size(card.Width * dpiScale, card.Height * dpiScale), Desk.Gap * dpiScale,
            _windows.Select(window => window.Bounds).ToList());
        item.X = Math.Round(spot.X);
        item.Y = Math.Round(spot.Y);
        _layout.Items.Add(item);
        Save();
        return item;
    }

    /// <summary>
    /// The free place for a new note that is closest to the bottom right corner: up that edge first, then the next column to the
    /// left. A full screen puts it in the corner itself.
    /// </summary>
    internal static Point NoteSpot(Rect area, Size size, double gap, IReadOnlyList<Rect> taken)
    {
        Point At(int column, int row) => new(area.Right - gap - size.Width - column * (size.Width + gap),
            area.Bottom - gap - size.Height - row * (size.Height + gap));
        for (var column = 0; (column + 1) * (size.Width + gap) <= area.Width; column++)
            for (var row = 0; (row + 1) * (size.Height + gap) <= area.Height; row++)
            {
                var spot = At(column, row);
                if (!taken.Any(other => other.IntersectsWith(new Rect(spot, size)))) return spot;
            }
        return At(0, 0);
    }

    /// <summary>The widgets have stepped away (the desktop shows its folders).</summary>
    internal bool Hidden => _hidden;

    public void Remove(DeskWidgetWindow window)
    {
        _layout.Items.Remove(window.Item);
        _windows.Remove(window);
        window.Widget.Removed();
        window.ClosingByManager = true;
        window.Close();
        Save();
    }

    public void Save()
    {
        if (_disposed) return; // Dispose writes the file itself, after the windows
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>The system closed a widget window (Explorer restarted and took its owner along).</summary>
    public void WindowLost(DeskWidgetWindow window)
    {
        _windows.Remove(window);
        if (_disposed) return;
        _recreateTimer.Stop();
        _recreateTimer.Start();
    }

    private void Reopen()
    {
        if (_disposed) return;
        foreach (var item in _layout.Items.Where(i => _windows.All(w => !ReferenceEquals(w.Item, i))).ToList()) Open(item);
    }

    /// <summary>Explorer came back (TaskbarCreated): hook the windows to the new desktop.</summary>
    public void Reattach()
    {
        foreach (var window in _windows) window.AttachToDesktop();
        Reopen();
    }

    public void SettingsChanged()
    {
        WeatherHub.Instance.SettingsMayHaveChanged();
        CalendarHub.Instance.UrlMayHaveChanged();
        foreach (var window in _windows) window.Widget.SettingsChanged();
        _dashboard?.Window?.SettingsChanged();
        _gallery?.SettingsChanged();
    }

    /// <summary>App window rectangles (physical pixels) on screen; widgets under one of them pause.</summary>
    public void UpdateCovers(IReadOnlyList<Rect> covers)
    {
        _covers = covers;
        foreach (var window in _windows) window.SetLive(!_hidden && IsUncovered(window));
    }

    /// <summary>
    /// The desktop with files shows only its folders and files: the widgets step away (and pause) meanwhile and
    /// come back on the clean desktop.
    /// </summary>
    public void SetHidden(bool hidden)
    {
        if (_hidden == hidden) return;
        _hidden = hidden;
        foreach (var window in _windows)
        {
            if (hidden)
            {
                window.SetLive(false);
                window.Hide();
            }
            else
            {
                window.Show();
                window.SetLive(IsUncovered(window));
            }
        }
        // A slideshow may have moved on while they were away.
        if (!hidden) CheckWallpaper();
    }

    private bool IsUncovered(DeskWidgetWindow window)
    {
        if (_covers.Count == 0) return true;
        return !_covers.Any(cover => cover.Contains(window.Bounds));
    }

    internal bool DashboardOpen => _dashboard?.IsOpen == true;

    /// <summary>Opens the dashboard on <paramref name="display"/>, or closes the one that is open.</summary>
    public void ToggleDashboard(string display)
    {
        if (_disposed) return;
        _dashboardDisplay = display;
        _dashboard ??= new DeskDashboard(() => new DeskDashboardWindow(_layout.Items.ToList(), DashScreen.Read, _dashboardDisplay, ChangedInDashboard, ShowGallery));
        _dashboard.Toggle();
    }

    /// <summary>A widget's option or text changed in the dashboard: it is saved, and the desktop view is built again.</summary>
    private void ChangedInDashboard(DeskItem item)
    {
        Save();
        if (!_disposed) _windows.FirstOrDefault(window => ReferenceEquals(window.Item, item))?.Rebuild();
    }

    public void ShowGallery()
    {
        if (_gallery is { } open)
        {
            open.Activate();
            return;
        }
        _gallery = new DeskGallery(this);
        _gallery.Closed += (_, _) => _gallery = null;
        _gallery.Show();
        _gallery.Activate();
    }

    /// <summary>Lines a dragged widget up with its neighbours (edges or one gap apart) and keeps it on screen.</summary>
    public Point Snap(DeskWidgetWindow window) => !_layout.Snap ? window.Bounds.Location
        : Snap(window.Bounds, _windows.Where(w => !ReferenceEquals(w, window)).Select(w => w.Bounds), window.DpiScale());

    /// <summary>The snapping itself, in pixels (the desktop shelves line up the same way): neighbours first, else a 4 DIP grid.</summary>
    internal static Point Snap(Rect bounds, IEnumerable<Rect> others, double scale)
    {
        var (x, y) = (bounds.X, bounds.Y);
        var size = bounds.Size;
        var magnet = 14 * scale;
        var gap = Desk.Gap * scale;
        var grid = 4 * scale;
        double? bestX = null, bestY = null;
        double distX = magnet, distY = magnet;
        foreach (var other in others)
        {
            foreach (var candidate in new[] { other.Left, other.Right + gap, other.Left - gap - size.Width, other.Right - size.Width })
            {
                var d = Math.Abs(x - candidate);
                if (d < distX) { distX = d; bestX = candidate; }
            }
            foreach (var candidate in new[] { other.Top, other.Bottom + gap, other.Top - gap - size.Height, other.Bottom - size.Height })
            {
                var d = Math.Abs(y - candidate);
                if (d < distY) { distY = d; bestY = candidate; }
            }
        }
        return new Point(bestX ?? Math.Round(x / grid) * grid, bestY ?? Math.Round(y / grid) * grid);
    }

    private void OnDisplaysChanged(object? sender, EventArgs e)
    {
        _dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_disposed) return;
            foreach (var window in _windows.Where(w => !w.IsMoving)) KeepOnScreen(window);
            UpdateCovers(_covers);
        });
    }

    public void KeepOnScreen(DeskWidgetWindow window, Point? position = null)
    {
        var monitor = Displays.MonitorFromWindow(window.Handle, 2);
        if (!Displays.TryGetAreas(monitor, out _, out var work)) return;
        var area = new Rect(work.X, work.Y, work.Width, work.Height);
        var preferredScale = double.IsFinite(window.Item.Scale) ? Math.Clamp(window.Item.Scale, DeskWidgetWindow.MinScale, DeskWidgetWindow.MaxScale) : 1;
        var size = Desk.Dimensions(window.Item.Size);
        var dpi = window.DpiScale();
        var fitted = Fit(position ?? window.Bounds.Location, new Size(size.Width * dpi, size.Height * dpi), area, preferredScale);
        window.SetScale(fitted.Scale);
        window.MoveTo(fitted.Position);
        var actual = window.Bounds.Location;
        var item = window.Item;
        if (item.PixelPosition && item.X == actual.X && item.Y == actual.Y) return;
        item.PixelPosition = true;
        item.X = actual.X;
        item.Y = actual.Y;
        Save();
    }

    internal static (Point Position, double Scale) Fit(Point point, Size size, Rect area, double preferredScale)
    {
        var scale = Math.Min(preferredScale, Math.Min(area.Width / size.Width, area.Height / size.Height));
        return (new Point(
            Math.Clamp(point.X, area.Left, Math.Max(area.Left, area.Right - size.Width * scale)),
            Math.Clamp(point.Y, area.Top, Math.Max(area.Top, area.Bottom - size.Height * scale))), scale);
    }

    /// <summary>First free place, filling columns from the left below the widget bar.</summary>
    private Point FindSpot(Size size)
    {
        var area = SystemParameters.WorkArea;
        var startX = area.Left + 32;
        var startY = area.Top + 96;
        var pixelScale = DeskWidgetWindow.SystemScale;
        var taken = _windows.Select(w =>
        {
            var b = w.Bounds;
            var rect = new Rect(b.X / pixelScale, b.Y / pixelScale, b.Width / pixelScale, b.Height / pixelScale);
            rect.Inflate(Desk.Gap / 2, Desk.Gap / 2);
            return rect;
        }).ToList();
        const double Step = (Desk.StripHeight + Desk.Gap) / 2;
        for (var x = startX; x + size.Width <= area.Right - 32; x += Desk.Unit + Desk.Gap)
        {
            for (var y = startY; y + size.Height <= area.Bottom - 40; y += Step)
            {
                var rect = new Rect(x, y, size.Width, size.Height);
                if (!taken.Any(t => t.IntersectsWith(rect))) return new Point(x, y);
            }
        }
        return new Point(area.Left + (area.Width - size.Width) / 2, area.Top + (area.Height - size.Height) / 2);
    }

    /// <summary>A first layout so the feature shows itself; everything can be moved or removed.</summary>
    private void AddDefaults()
    {
        var area = SystemParameters.WorkArea;
        var x = area.Left + 32;
        var y = area.Top + 96;
        var step = Desk.Unit + Desk.Gap;
        void Put(string kind, DeskSize size, double left, double top) =>
            _layout.Items.Add(new DeskItem { Kind = kind, Size = size, X = left, Y = top });
        Put("analog", DeskSize.Small, x, y);
        Put("weather", DeskSize.Small, x + step, y);
        Put("calendar", DeskSize.Medium, x, y + step);
        Put("music", DeskSize.Strip, x, y + step * 2);
        Put("cpu", DeskSize.Mini, x, y + step * 2 + Desk.StripHeight + Desk.Gap);
        Put("ram", DeskSize.Mini, x + step, y + step * 2 + Desk.StripHeight + Desk.Gap);
    }

    public void Dispose()
    {
        _disposed = true;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        Services.WallpaperGallery.Applied -= OnWallpaperChosen;
        _saveTimer.Stop();
        _recreateTimer.Stop();
        _wallpaperTimer.Stop();
        _dashboard?.Close();
        _gallery?.Close();
        foreach (var window in _windows.ToList())
        {
            window.ClosingByManager = true;
            window.Close();
        }
        _windows.Clear();
        // After the windows: a sticky note hands over what was typed last when it closes.
        DeskStore.Save(_layout);
    }
}
