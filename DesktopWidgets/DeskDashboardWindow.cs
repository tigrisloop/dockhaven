using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven.DesktopWidgets;

/// <summary>A display as the dashboard needs it; bounds and work area in physical pixels.</summary>
internal readonly record struct DashScreen(string Id, Rect Bounds, Rect Work, double Scale, bool Primary)
{
    internal static IReadOnlyList<DashScreen> Read()
    {
        var screens = new List<DashScreen>();
        foreach (var display in Displays.Read())
        {
            if (!Displays.TryGetAreas(display.Handle, out var bounds, out var work)) continue;
            screens.Add(new(display.Id, new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height),
                new Rect(work.X, work.Y, work.Width, work.Height), Displays.MonitorDpi(display, 0) / 96d, display.Primary));
        }
        return screens;
    }
}

/// <summary>Where the cards of the dashboard stand, as plain sums.</summary>
internal static class DeskDashboardLayout
{
    private const double Gap = 8;

    private readonly record struct Wanted(int Screen, Point At, Size Size);

    /// <summary>
    /// One place per item, in units of the target display's work area. A widget keeps its place relative to its own display (on
    /// the target display itself that is exactly where it is). Widgets of different displays that would cover each other are moved
    /// to the nearest free place; where there is none, everything gets smaller.
    /// </summary>
    internal static IReadOnlyList<Rect> Place(IReadOnlyList<DeskItem> items, IReadOnlyList<DashScreen> screens, int target)
    {
        var to = screens[target];
        var room = new Size(to.Work.Width / to.Scale, to.Work.Height / to.Scale);
        var primary = screens.FirstOrDefault(screen => screen.Primary) is { Scale: > 0 } main ? main.Scale : to.Scale;
        var wanted = items.Select(item => Want(item, screens, primary, room)).ToArray();
        for (var shrink = 1d; ; shrink *= 0.85)
        {
            var places = TryPlace(wanted, target, room, shrink, out var clear);
            if (clear || shrink < 0.35) return places;
        }
    }

    private static Wanted Want(DeskItem item, IReadOnlyList<DashScreen> screens, double primaryScale, Size room)
    {
        var x = double.IsFinite(item.X) ? item.X : 0;
        var y = double.IsFinite(item.Y) ? item.Y : 0;
        if (!item.PixelPosition) (x, y) = (x * primaryScale, y * primaryScale);
        var card = Desk.Dimensions(item.Size);
        var scale = double.IsFinite(item.Scale) ? Math.Clamp(item.Scale, DeskWidgetWindow.MinScale, DeskWidgetWindow.MaxScale) : 1;

        var source = 0;
        var nearest = double.MaxValue;
        for (var i = 0; i < screens.Count; i++)
        {
            var area = screens[i].Work;
            var center = new Point(x + card.Width * scale * screens[i].Scale / 2, y + card.Height * scale * screens[i].Scale / 2);
            var away = new Vector(center.X - Math.Clamp(center.X, area.Left, area.Right), center.Y - Math.Clamp(center.Y, area.Top, area.Bottom)).Length;
            if (away < nearest) (source, nearest) = (i, away);
        }
        var from = screens[source];
        var size = new Size(from.Work.Width / from.Scale, from.Work.Height / from.Scale);
        scale = Math.Min(scale, Math.Min(size.Width / card.Width, size.Height / card.Height));
        // Places may stretch further apart than the cards grow, so two that did not overlap still do not.
        var (across, down) = (room.Width / size.Width, room.Height / size.Height);
        var fit = Math.Min(1, Math.Min(across, down));
        return new(source, new Point((x - from.Work.X) / from.Scale * across, (y - from.Work.Y) / from.Scale * down),
            new Size(card.Width * scale * fit, card.Height * scale * fit));
    }

    private static Rect[] TryPlace(Wanted[] wanted, int target, Size room, double shrink, out bool clear)
    {
        clear = true;
        var places = new Rect[wanted.Length];
        var placed = new List<(Rect Rect, int Screen, bool Moved)>();
        // The target display's own widgets first: they keep their places.
        foreach (var i in Enumerable.Range(0, wanted.Length).OrderBy(i => wanted[i].Screen == target ? 0 : 1))
        {
            var (screen, at, full) = wanted[i];
            var size = new Size(full.Width * shrink, full.Height * shrink);
            var (right, bottom) = (Math.Max(0, room.Width - size.Width), Math.Max(0, room.Height - size.Height));
            var rect = new Rect(new Point(Math.Clamp(at.X, 0, right), Math.Clamp(at.Y, 0, bottom)), size);
            var moved = false;
            // Its own display's neighbours may lie on each other as on the desktop, but not one that was moved there.
            if (placed.Any(other => (other.Moved || other.Screen != screen) && Overlap(rect, other.Rect)))
            {
                var xs = placed.SelectMany(o => new[] { o.Rect.Right + Gap, o.Rect.Left - size.Width - Gap }).Append(0).Append(right).Append(rect.X)
                    .Where(v => v >= 0 && v <= right).ToList();
                var ys = placed.SelectMany(o => new[] { o.Rect.Bottom + Gap, o.Rect.Top - size.Height - Gap }).Append(0).Append(bottom).Append(rect.Y)
                    .Where(v => v >= 0 && v <= bottom).ToList();
                var free = xs.SelectMany(x => ys.Select(y => new Rect(new Point(x, y), size)))
                    .Where(spot => !placed.Any(other => Overlap(spot, other.Rect)))
                    .OrderBy(spot => (spot.TopLeft - rect.TopLeft).LengthSquared).Take(1).ToList();
                if (free.Count == 0) clear = false;
                else (rect, moved) = (free[0], true);
            }
            places[i] = rect;
            placed.Add((rect, screen, moved));
        }
        return places;
    }

    private static bool Overlap(Rect a, Rect b) =>
        a.Left < b.Right - 0.01 && b.Left < a.Right - 0.01 && a.Top < b.Bottom - 0.01 && b.Top < a.Bottom - 0.01;

    /// <summary>The order of the keyboard: row by row as the cards stand, each row from the side the language starts at.</summary>
    internal static IReadOnlyList<int> ReadingOrder(IReadOnlyList<Rect> places, bool rightToLeft)
    {
        var rows = new int[places.Count];
        var (row, top) = (0, double.NegativeInfinity);
        foreach (var i in Enumerable.Range(0, places.Count).OrderBy(i => places[i].Top))
        {
            if (places[i].Top - top > 40) (row, top) = (row + 1, places[i].Top);
            rows[i] = row;
        }
        return Enumerable.Range(0, places.Count).OrderBy(i => rows[i]).ThenBy(i => rightToLeft ? -places[i].Right : places[i].Left).ToList();
    }
}

/// <summary>
/// The second view of one desktop widget: the same saved item and the same shared services, in the dashboard. It lives only
/// while the dashboard is open and never moves, resizes or removes the widget.
/// </summary>
internal sealed class DeskDashboardCard : UserControl, IDeskHost, IDisposable
{
    private readonly DeskCardFace _face = new();
    private readonly Viewbox _viewport;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private readonly Action<DeskItem> _changed;
    private bool _disposed;

    public DeskItem Item { get; }
    public bool IsLive { get; private set; }
    public bool Mirror => true;
    internal DeskKind Kind { get; }
    internal DeskWidget Widget { get; }
    internal Rect Place { get; private set; }

    internal DeskDashboardCard(DeskItem item, DeskKind kind, Action<DeskItem> changed)
    {
        Item = item;
        Kind = kind;
        _changed = changed;
        Widget = kind.Create();
        Widget.Host = this;

        Focusable = true;
        IsTabStop = true; // a UserControl is none by default, and a clock has nothing else to stop on
        FocusVisualStyle = DeskUi.FocusRing;
        AutomationProperties.SetName(this, kind.Name);
        _viewport = new Viewbox { Child = _face.Root };
        Content = _viewport;
        // Right click, Shift+F10 and the menu key: the widget's own entries.
        ContextMenu = new ContextMenu { FlowDirection = UiText.Current.FlowDirection };
        ContextMenuOpening += OnMenu;

        Widget.CoversChanged += Cover;
        Rebuild();
        IsLive = true;
        Widget.Attach();
        Widget.Tick();
        _timer.Tick += (_, _) => Widget.Tick();
        if (Widget.Interval is { } interval)
        {
            _timer.Interval = interval;
            _timer.Start();
        }
    }

    public void Save() => _changed(Item);

    public void FocusInput(IInputElement element) => Keyboard.Focus(element);

    public void Rebuild()
    {
        if (_disposed) return;
        // The new view takes the keyboard where the old one had it.
        var at = IsKeyboardFocusWithin ? Stops().IndexOf((UIElement)Keyboard.FocusedElement) : -1;
        _face.SetSize(Desk.Dimensions(Item.Size), Desk.Padding(Item.Size), Widget.Bare);
        _face.Card.Child = Widget.Build();
        Cover();
        if (IsLive) Widget.Tick();
        if (at < 0) return;
        UpdateLayout();
        var stops = Stops();
        Keyboard.Focus(stops.Count == 0 ? this : stops[Math.Min(at, stops.Count - 1)]);
    }

    private List<UIElement> Stops()
    {
        var stops = new List<UIElement>();
        Walk(_face.Card);
        return stops;

        void Walk(DependencyObject node)
        {
            if (node is UIElement { Visibility: not Visibility.Visible }) return;
            if (node is UIElement { Focusable: true, IsEnabled: true } element) stops.Add(element);
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>()) Walk(child);
        }
    }

    private void Cover()
    {
        if (_face.Covered == Widget.Covers) return;
        _face.Covered = Widget.Covers;
        _face.Apply();
    }

    internal void Stand(Rect place, Rect glass)
    {
        Place = place;
        Width = _viewport.Width = place.Width;
        Height = _viewport.Height = place.Height;
        Canvas.SetLeft(this, place.X);
        Canvas.SetTop(this, place.Y);
        _face.Place(glass);
    }

    private void OnMenu(object sender, ContextMenuEventArgs e)
    {
        if (e.OriginalSource is TextBoxBase) return; // the text field's own menu
        var menu = ContextMenu!;
        menu.Items.Clear();
        var title = new MenuItem { Header = Kind.Name, IsEnabled = false };
        if (TryFindResource("MenuSectionHeading") is Style heading) title.Style = heading;
        menu.Items.Add(title);
        Widget.AddMenuItems(menu);
        if (menu.Items.Count == 1) e.Handled = true;
    }

    /// <summary>What the card shows, for a screen reader that lands on it.</summary>
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (ReferenceEquals(e.NewFocus, this)) AutomationProperties.SetHelpText(this, DeskUi.TextsIn(_face.Card));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _timer.Stop();
        IsLive = false;
        Widget.CoversChanged -= Cover;
        Widget.Detach();
        Widget.Dispose();
        _disposed = true;
    }
}

/// <summary>
/// The dashboard: one topmost window that dims a display and shows the desktop widgets above every window. Esc, a click on the
/// dim area or another window closes it.
/// </summary>
internal sealed class DeskDashboardWindow : Window
{
    private readonly Canvas _canvas = new();
    private readonly Grid _root = new() { Background = Dockhaven.Widgets.Ui.Solid("#B3000000") };
    private readonly List<DeskDashboardCard> _saved = [];
    private readonly Func<IReadOnlyList<DashScreen>> _screens;
    private readonly string? _display;
    private readonly nint _back;
    private readonly Action<nint> _giveFocus;
    private DeskButton? _add;
    private Rect _bounds;
    private bool _closing;
    private bool _pressedDim;

    /// <summary>The cards in the order of the keyboard.</summary>
    internal IReadOnlyList<DeskDashboardCard> Cards { get; private set; } = [];

    internal DeskDashboardWindow(IReadOnlyList<DeskItem> items, Func<IReadOnlyList<DashScreen>> screens, string? display,
        Action<DeskItem> changed, Action addWidget, Func<string, DeskKind?>? find = null,
        Func<nint>? foreground = null, Action<nint>? giveFocus = null)
    {
        _back = (foreground ?? GetForegroundWindow)(); // before it is shown
        _giveFocus = giveFocus ?? (window => SetForegroundWindow(window));
        _screens = screens;
        _display = display;
        MinimizeGuard.Watch(this, Arrange);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;
        Title = UiText.Get("DeskDashboardShortcut");
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        Language = UiText.ContentLanguage;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        KeyboardNavigation.SetTabNavigation(_root, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(_root, KeyboardNavigationMode.Cycle);

        find ??= DeskCatalog.Find;
        foreach (var item in items)
            if (find(item.Kind) is { } kind) _saved.Add(new DeskDashboardCard(item, kind, changed));
        Cards = [.. _saved];
        _root.Children.Add(_canvas);
        if (_saved.Count == 0) _root.Children.Add(Nothing(addWidget));
        Content = _root;
        Arrange();

        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Escape(e.OriginalSource);
        };
        MouseLeftButtonDown += (_, e) => _pressedDim = IsDim(e.OriginalSource);
        MouseLeftButtonUp += (_, e) =>
        {
            if (_pressedDim && IsDim(e.OriginalSource)) Leave();
            _pressedDim = false;
        };
        // Alt+Tab, a click on another display, an app a widget just opened. A dialog of its own ("Add app…") does not close it:
        // Windows would take the dialog down with its owner.
        Deactivated += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            var mine = new WindowInteropHelper(this).Handle;
            if (mine == 0 || !BelongsTo(GetForegroundWindow(), mine, window => GetWindow(window, 4 /* owner */))) Dismiss();
        });
        // Alt+Tab away from a dialog of its own deactivates only the program, not this window.
        if (Application.Current is { } app && app.Dispatcher.CheckAccess()) app.Deactivated += OnAppDeactivated;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
        SessionPause.Changed += OnPause;
    }

    /// <summary>Whether <paramref name="window"/> is <paramref name="owner"/> or a dialog of it.</summary>
    internal static bool BelongsTo(nint window, nint owner, Func<nint, nint> ownerOf)
    {
        for (var at = window; at != 0; at = ownerOf(at))
            if (at == owner) return true;
        return false;
    }

    private bool IsDim(object source) => ReferenceEquals(source, _root) || ReferenceEquals(source, _canvas);

    private StackPanel Nothing(Action addWidget)
    {
        var text = DeskUi.T(UiText.Get("DeskDashboardEmpty"), 18, FontWeights.SemiBold);
        text.TextWrapping = TextWrapping.Wrap;
        text.TextAlignment = TextAlignment.Center;
        var label = DeskUi.T(Desk.L("Widget ekle…", "Add widget…", "إضافة أداة…"), 14, FontWeights.SemiBold);
        label.Margin = new Thickness(18, 8, 18, 8);
        _add = new DeskButton(label, () =>
        {
            Dismiss();
            addWidget();
        }, background: DeskUi.InsetHover) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
        return new StackPanel
        {
            MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            FlowDirection = UiText.Current.FlowDirection, Children = { text, _add }
        };
    }

    /// <summary>Stands the window on its display and the cards in it.</summary>
    private void Arrange()
    {
        var screens = _screens();
        if (screens.Count == 0) return;
        var target = 0;
        for (var i = 0; i < screens.Count; i++)
        {
            if (screens[i].Primary) target = i;
            if (screens[i].Id == _display) { target = i; break; }
        }
        var to = screens[target];
        _bounds = to.Bounds;
        Width = _root.Width = to.Bounds.Width / to.Scale;
        Height = _root.Height = to.Bounds.Height / to.Scale;
        _canvas.Margin = new Thickness((to.Work.X - to.Bounds.X) / to.Scale, (to.Work.Y - to.Bounds.Y) / to.Scale, 0, 0);

        var places = DeskDashboardLayout.Place(_saved.Select(card => card.Item).ToList(), screens, target);
        // The glass asks in the units of the desktop widgets: what stands behind the card on screen.
        var units = DeskWidgetWindow.SystemScale;
        for (var i = 0; i < _saved.Count; i++)
        {
            var place = places[i];
            _saved[i].Stand(place, new Rect((to.Work.X + place.X * to.Scale) / units, (to.Work.Y + place.Y * to.Scale) / units,
                place.Width * to.Scale / units, place.Height * to.Scale / units));
        }
        var order = DeskDashboardLayout.ReadingOrder(places, UiText.Current.FlowDirection == FlowDirection.RightToLeft);
        Cards = order.Select(i => _saved[i]).ToList();
        if (!_canvas.Children.Cast<UIElement>().SequenceEqual(Cards))
        {
            var focus = Keyboard.FocusedElement;
            _canvas.Children.Clear();
            foreach (var card in Cards) _canvas.Children.Add(card);
            if (IsKeyboardFocusWithin) Keyboard.Focus(focus);
        }
        Position();
    }

    private void Position()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0) return;
        SetWindowPos(handle, -1 /* topmost */, (int)_bounds.X, (int)_bounds.Y, (int)_bounds.Width, (int)_bounds.Height, 0x0010 /* no activation */);
    }

    /// <summary>Shows it with the keyboard on the first card.</summary>
    internal void Present()
    {
        Show();
        if (_closing) return;
        Activate();
        TakeKeyboard(handle =>
        {
            SetForegroundWindow(handle);
            return GetForegroundWindow() == handle;
        });
    }

    /// <summary>Without the front, Esc and typing would go to the program behind: then there is no dashboard.</summary>
    internal void TakeKeyboard(Func<nint, bool> take)
    {
        if (!take(new WindowInteropHelper(this).Handle))
        {
            Dismiss();
            return;
        }
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!_closing) Keyboard.Focus((IInputElement?)Cards.FirstOrDefault() ?? _add);
        });
    }

    /// <summary>Esc closes the innermost thing: a menu does that itself, then a text field is left, then the dashboard closes.</summary>
    internal void Escape(object source)
    {
        if (source is not TextBoxBase box)
        {
            Leave();
            return;
        }
        for (DependencyObject? node = box; node is not null; node = LogicalTreeHelper.GetParent(node))
            if (node is DeskDashboardCard card)
            {
                card.Focus();
                return;
            }
        Focus(); // the field is already gone (a new task that was given up)
    }

    /// <summary>Closed by the person here (Esc, the dim area, the shortcut): what was in front comes back.</summary>
    internal void Leave()
    {
        if (_closing) return;
        if (_back != 0) _giveFocus(_back); // while this window still has the front, so that Windows allows it
        Close();
    }

    private void Dismiss()
    {
        if (!_closing) Close();
    }

    internal void SettingsChanged()
    {
        foreach (var card in _saved) card.Widget.SettingsChanged();
    }

    internal void DisplaysChanged()
    {
        if (!_closing) Arrange();
    }

    private void OnAppDeactivated(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Dismiss);

    private void OnDisplaysChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, DisplaysChanged);

    private void OnPause() => Dispatcher.BeginInvoke(() =>
    {
        if (SessionPause.Paused) Dismiss();
    });

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Position();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Position);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        SessionPause.Changed -= OnPause;
        if (Application.Current is { } app && app.Dispatcher.CheckAccess()) app.Deactivated -= OnAppDeactivated;
        foreach (var card in _saved) card.Dispose();
        base.OnClosed(e);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint command);
}

/// <summary>The one dashboard: a window while it is open, nothing while it is closed.</summary>
internal sealed class DeskDashboard(Func<DeskDashboardWindow> create, bool show = true)
{
    internal DeskDashboardWindow? Window { get; private set; }
    internal bool IsOpen => Window is not null;

    internal void Open()
    {
        if (Window is not null) return;
        var window = create();
        window.Closed += (_, _) => Window = null;
        Window = window;
        if (show) window.Present();
    }

    internal void Close() => Window?.Close();

    internal void Toggle()
    {
        if (IsOpen) Window!.Leave();
        else Open();
    }
}
