using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

internal sealed partial class DockWindow : Window
{
    private static readonly Brush Panel = ColorBrush("#F2202531");
    private static readonly Brush Stroke = ColorBrush("#FF4F5B6D");
    private static readonly Brush Active = ColorBrush("#FF7CCEFF");
    private static readonly Brush Positive = ColorBrush("#FF66EEA3");
    private static readonly FontFamily Latin = new(new Uri("pack://application:,,,/"), "./Assets/Fonts/#Inter");
    internal static readonly FontFamily Arabic = new(new Uri("pack://application:,,,/"), "./Assets/Fonts/#Noto Sans Arabic");
    private readonly App _app;
    private readonly Grid _root = new() { ClipToBounds = true };
    private readonly Border _panel = new() { CornerRadius = new(17), BorderThickness = new(0.5), BorderBrush = Stroke, Background = Panel };
    private readonly Border _grip = new() { Background = Active, CornerRadius = new(3), Width = 40, Height = 4, Visibility = Visibility.Collapsed };
    private readonly EffectsLayer _effects = new() { AlwaysDark = true };
    private readonly StackPanel _items = new();
    private readonly ScrollViewer _scroll = new() { Focusable = false };
    private readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromMilliseconds(340) };
    private readonly List<(Pin App, Button Button, Border Indicator)> _buttons = [];
    private (Pin App, bool Pinned)[] _entries = [];
    private HwndSource? _source;
    private bool _collapsed;
    private bool _fullScreen;
    private bool _usingKeyboard;
    private bool _laidOut;
    private bool _frost;
    private bool _strongGlass;
    private int _itemSize;
    private int _baseButtons;
    private Button? _allApps;
    private bool _showNetwork;
    private bool _arabic;
    private TextBlock? _network;
    private ContextMenu? _openMenu;
    private (IReadOnlyDictionary<string, string>? Icons, bool Pack, AppTheme Theme) _iconChoices;
    private nint _pressedForeground;
    private AppBarReservation? _reservation;

    internal Display Display { get; set; }
    private Preferences Prefs => _app.Prefs;
    private bool AutoHideOn => MonitorDock.EffectiveAutoHide(Profile, Prefs.AutoHide);
    private MonitorDock? Profile => Prefs.MonitorDocks.GetValueOrDefault(Display.Key);
    private Edge DockEdge => Profile?.Edge is { } edge && Enum.IsDefined(edge) ? edge : Prefs.Edge;
    private int IconSize => Math.Clamp(Profile?.Size ?? Prefs.Size, 26, 70);
    private List<Pin> DockPins => Profile?.Pins ?? Prefs.Pins;
    private bool Vertical => DockEdge is Edge.Left or Edge.Right;

    internal DockWindow(App app, Display display)
    {
        _app = app;
        Display = display;
        Title = "Dockhaven";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        UseLayoutRounding = true;
        Foreground = Brushes.White;
        Width = Height = 64;
        GpuTransparency.Prepare(this);
        MinimizeGuard.Watch(this, Reposition);
        _scroll.Content = _items;
        _scroll.Padding = new(5);
        _scroll.PreviewMouseWheel += (_, e) =>
        {
            var group = _buttons.FirstOrDefault(item => item.Button.IsMouseOver);
            if (group.App is not null && WindowPlacement.Cycle(Windows(group.App), _app.LastForeground, e.Delta))
            {
                e.Handled = true;
                return;
            }
            if (Vertical || _scroll.ScrollableWidth <= 0) return;
            _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - e.Delta / 3d);
            e.Handled = true;
        };
        _scroll.PreviewMouseLeftButtonDown += (_, _) => _pressedForeground = _app.LastForeground;
        _root.Children.Add(_panel);
        _root.Children.Add(_effects);
        _root.Children.Add(_scroll);
        _root.Children.Add(_grip);
        Content = _root;
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            if (!IsMouseOver && _openMenu?.IsOpen != true && !(_usingKeyboard && IsActive && IsKeyboardFocusWithin)) SetCollapsed(AutoHideOn);
        };
        MouseEnter += (_, _) => { _hideTimer.Stop(); SetCollapsed(false); };
        MouseLeave += (_, _) => StartHide();
        PreviewKeyDown += (_, _) => _usingKeyboard = true;
        PreviewMouseDown += (_, _) => _usingKeyboard = false;
        Deactivated += (_, _) => { _usingKeyboard = false; StartHide(); };
        IsKeyboardFocusWithinChanged += (_, _) => StartHide();
        _app.Internet.Changed += UpdateNetwork;
        _app.FeaturePreferences.Changed += IconChoicesChanged;
        _app.FeaturePreferences.Changed += ShowShortcutTips;
        _app.FeaturePreferences.Changed += AlertSettingsChanged;
        IsVisibleChanged += (_, _) => Reposition();   // the strip is reserved once the dock is on screen and given back when it is hidden
        AllowDrop = true;
        Drop += OnDrop;
        ContextMenu = new();
        ContextMenuOpening += (_, _) => BuildMenu();
        GlassQuality.Changed += GlassQualityChanged;
        // The effect follows Dockhaven's own animation switch, the battery saver and a locked or dark screen, as the main dock does.
        PowerSaver.Changed += GlassQualityChanged;
        SessionPause.Changed += GlassQualityChanged;
        Closed += (_, _) =>
        {
            _hideTimer.Stop();
            _app.Internet.Changed -= UpdateNetwork;
            _app.FeaturePreferences.Changed -= IconChoicesChanged;
            _app.FeaturePreferences.Changed -= ShowShortcutTips;
            _app.FeaturePreferences.Changed -= AlertSettingsChanged;
            GlassQuality.Changed -= GlassQualityChanged;
            PowerSaver.Changed -= GlassQualityChanged;
            SessionPause.Changed -= GlassQualityChanged;
        };
    }

    private void GlassQualityChanged() => Dispatcher.BeginInvoke(UpdateEffect);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _source = HwndSource.FromHwnd(Displays.Handle(this))!;
        _source.AddHook(Message);
        Loaded += (_, _) => GpuTransparency.Apply(this);
    }

    private nint Message(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message is 0x02E0 or 0x007E or 0x001A) _app.QueueDisplays();
        return 0;
    }

    internal void ApplyOptions()
    {
        FontFamily = Prefs.Arabic ? Arabic : Latin;
        _items.FlowDirection = Prefs.Arabic && !Vertical ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        _items.Orientation = Vertical ? Orientation.Vertical : Orientation.Horizontal;
        var thickness = IconSize + 12d;
        _scroll.HorizontalScrollBarVisibility = Vertical ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden;
        _scroll.VerticalScrollBarVisibility = Vertical ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
        _grip.Width = Vertical ? 4 : thickness;
        _grip.Height = Vertical ? thickness : 4;
        if (!AutoHideOn) SetCollapsed(false);
        else StartHide();
        RefreshItems();
        UpdateEffect();
        Reposition();
    }

    internal void Reposition()
    {
        if (_source is null) return;
        var hwnd = _source.Handle;
        Displays.MoveToDisplay(hwnd, Display);
        var scale = Math.Max(96u, Displays.MonitorDpi(Display, hwnd)) / 96d;
        var length = _collapsed ? 66 : Math.Max(126, _entries.Length * IconSize + _baseButtons * IconSize + (_showNetwork ? 56 : 0) + 12);
        var depth = _collapsed ? 8 : IconSize + 12;
        // Maximized windows stop at this dock: its strip is reserved on this display only, and only while the dock stays out (no auto-hide).
        if (_reservation is null)
        {
            _reservation = new AppBarReservation(this, ReserveSpec);
            _reservation.Changed += Reposition; // Windows moved the strip by itself (sleep, a display, another bar): stand on the new one
        }
        _reservation.Update();
        var work = Display.Work;
        if (_reservation.Reserved is { } strip) work = WithStrip(work, DockEdge, strip);
        var rect = Displays.Place(work, DockEdge, scale, length, depth);
        if (_laidOut && Displays.Bounds(hwnd) == rect) return;
        Displays.Move(hwnd, rect);
        _laidOut = true;
    }

    internal Edge CurrentEdge => DockEdge;
    internal bool ReservesStrip => _reservation?.Reserved is not null;

    /// <summary>What the settings say: a visible dock that does not auto-hide must reserve its strip (the check compares this with what really happened).</summary>
    internal bool ShouldReserveStrip => AppBarReservation.ShouldReserve(AutoHideOn, IsVisible);

    /// <summary>The strip this dock holds back from maximized windows: the dock's own depth and its gap to the edge, on this display.</summary>
    private AppBarReservation.Spec? ReserveSpec()
    {
        if (_source is null || !AppBarReservation.ShouldReserve(AutoHideOn, IsVisible) || !Displays.TryGetAreas(Display.Handle, out var monitor, out _)) return null;
        var scale = Math.Max(96u, Displays.MonitorDpi(Display, _source.Handle)) / 96d;
        var gap = (int)Math.Round(8 * scale);
        return new AppBarReservation.Spec(DockEdge, monitor, (int)Math.Round((IconSize + 12) * scale) + 2 * gap);
    }

    /// <summary>The display's work area, grown back out to the outer side of the strip the dock itself reserved (so the dock sits on its own strip).</summary>
    internal static Int32Rect WithStrip(Int32Rect work, Edge edge, Int32Rect strip) => edge switch
    {
        Edge.Top => new(work.X, strip.Y, work.Width, work.Y + work.Height - strip.Y),
        Edge.Left => new(strip.X, work.Y, work.X + work.Width - strip.X, work.Height),
        Edge.Right => new(work.X, work.Y, strip.X + strip.Width - work.X, work.Height),
        _ => new(work.X, work.Y, work.Width, strip.Y + strip.Height - work.Y)
    };

    private void StartHide()
    {
        if (AutoHideOn && !_collapsed && !IsMouseOver && _openMenu?.IsOpen != true) _hideTimer.Start();
    }

    private void SetCollapsed(bool collapse)
    {
        if (_collapsed == collapse) return;
        _collapsed = collapse;
        _panel.Visibility = _scroll.Visibility = collapse ? Visibility.Collapsed : Visibility.Visible;
        _grip.Visibility = collapse ? Visibility.Visible : Visibility.Collapsed;
        UpdateEffect();
        Reposition();
    }

    internal void RefreshGlass() { if (Prefs.Glass) UpdateEffect(); }

    /// <summary>The full dock's word, when it is there; without it the compact dock asks for itself.</summary>
    internal bool FullScreenInFront => _fullScreen || _app.FullScreenAppInFront();

    /// <summary>A full-screen app came to the front or left (the main dock's tracker says so): the moving effect waits meanwhile.</summary>
    internal void SetFullScreen(bool inFront)
    {
        _fullScreen = inFront;
        UpdateEffect();
    }

    /// <summary>The frost behind the compact dock: only when glass is on, nothing forces it off and the effective quality is not Solid.</summary>
    internal static bool WantsFrost(bool highContrast, bool collapsed, bool glassSetting, GlassLevel quality) =>
        !highContrast && !collapsed && glassSetting && quality != GlassLevel.Solid;

    private void UpdateEffect()
    {
        _effects.SetKind(Prefs.Effects, !_collapsed && AnimationPolicy.Allowed && !SessionPause.Paused && !SystemParameters.HighContrast && !_fullScreen);
        var frost = WantsFrost(SystemParameters.HighContrast, _collapsed, Prefs.Glass, GlassQuality.Effective);
        var strongGlass = frost && WindowPlacement.IsZoomed(_app.LastForeground)
            && Displays.MonitorFromWindow(_app.LastForeground, 0) == Display.Handle;
        if (frost != _frost || strongGlass != _strongGlass)
        {
            if (!frost) GpuTransparency.Unfrost(this);
            _frost = frost;
            _strongGlass = strongGlass;
            _panel.Background = frost && GpuTransparency.Frost(this, Color.FromArgb(strongGlass ? (byte)185 : (byte)108, 27, 34, 46))
                ? ColorBrush(strongGlass ? "#50202531" : "#20202531") : Panel;
        }
        if (SystemParameters.HighContrast)
        {
            _panel.Background = SystemColors.WindowBrush;
            _panel.BorderBrush = SystemColors.WindowTextBrush;
            Foreground = SystemColors.WindowTextBrush;
        }
        else
        {
            _panel.BorderBrush = Stroke;
            Foreground = Brushes.White;
            if (!frost) _panel.Background = Panel;
        }
    }

    private IEnumerable<TrackedWindow> Windows(Pin pin) => _app.Tracker.Snapshot.Where(w => w.MatchesTarget(pin.Target) || SameApp(pin.Target, w.ExecutablePath));
    private static bool SameApp(string a, string? b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
        var name = Path.GetFileName(a);
        return b is not null && (name.Equals("notepad.exe", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) &&
            name.Equals(Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);
    }

    internal void RefreshItems()
    {
        using var busy = UiWatchdog.Doing(UiWork.DockItems);
        var entries = DockPins.Select(p => (App: p, Pinned: true));
        if (Prefs.RunningApps && Profile?.PinsOnly != true)
            entries = entries.Concat(_app.Tracker.Snapshot
                .Where(window => !DockPins.Any(pin => window.MatchesTarget(pin.Target) || SameApp(pin.Target, window.ExecutablePath)))
                .Where(window => window.DockTarget is not null && !AppRules.HiddenFromDock(Prefs.WindowRules, window))
                .DistinctBy(window => window.DockTarget, StringComparer.OrdinalIgnoreCase)
                .Select(window => (new Pin(window.IsBrowserApp
                    ? Services.Notifications.NotificationApps.Name(window.AppId!)
                    : Path.GetFileNameWithoutExtension(window.DockTarget!), window.DockTarget!), false)));
        var next = entries.ToArray();
        if (!_entries.SequenceEqual(next) || _itemSize != IconSize || _baseButtons == 0 || _showNetwork != Prefs.Internet || _arabic != Prefs.Arabic)
        {
            _entries = next;
            _itemSize = IconSize;
            _showNetwork = Prefs.Internet;
            _arabic = Prefs.Arabic;
            RebuildButtons();
            Reposition();
        }
        foreach (var (pin, _, indicator) in _buttons)
            ApplyIndicator(indicator, Windows(pin).Count());
        ShowAlertDots();
    }

    private void RebuildButtons()
    {
        _items.Children.Clear();
        _buttons.Clear();
        _network = null;
        _baseButtons = 3;
        _iconChoices = IconChoices;
        var (start, _) = SystemIcons.Resolve(SystemIcon.Start, _iconChoices.Icons, _iconChoices.Pack);
        _items.Children.Add(PictureButton(start, _app.T("Open app launcher", "فتح مشغّل التطبيقات"), (_, _) => OpenStart()));
        _items.Children.Add(AllAppsButton());
        foreach (var (pin, pinned) in _entries)
        {
            var button = ActionButton("\uECAA", Label(pin), (_, _) => { if (!RunClickAction(pin, MouseButton.Left)) InvokeApp(pin); });
            button.MouseUp += (_, e) => { if (e.ChangedButton == MouseButton.Middle && RunClickAction(pin, MouseButton.Middle)) e.Handled = true; };
            var layer = new Grid();
            var pixels = (int)Math.Ceiling(IconSize * .61 * VisualTreeHelper.GetDpi(this).DpiScaleX);
            if (Icons.Get(pin.Target, pixels) is { } icon && !Services.ShellHelper.IsStandIn(icon))
                layer.Children.Add(new Image { Source = icon, Width = IconSize * .61, Height = IconSize * .61 });
            else
                layer.Children.Add(new TextBlock { Text = Label(pin)[..1].ToUpperInvariant(), FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            var dot = new Border { Height = 7, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Child = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom } };
            layer.Children.Add(dot);
            layer.Children.Add(AlertDot());
            button.Content = layer;
            button.ContextMenu = new();
            button.ContextMenuOpening += (_, _) => BuildAppMenu(button.ContextMenu, pin, pinned);
            // The same "drop files on a dock icon to open them with that app" the main dock has (setting: Drop on dock items).
            button.AllowDrop = true;
            button.DragOver += (_, e) => { if (_app.FeaturePreferences.Current.DropOnDockItems) DockItemDrop.DragOver(e, new Models.DockApp(pin.Name, pin.Target)); };
            button.Drop += (_, e) => { if (_app.FeaturePreferences.Current.DropOnDockItems) DockItemDrop.Drop(e, new Models.DockApp(pin.Name, pin.Target)); };
            AutomationProperties.SetName(button, Label(pin));
            _buttons.Add((pin, button, dot));
            _items.Children.Add(button);
        }
        if (Prefs.Internet)
        {
            _network = new() { FlowDirection = FlowDirection.LeftToRight, FontSize = 11 };
            var network = ActionButton("", _app.T("Internet latency", "زمن استجابة الإنترنت"), (_, _) => _app.Internet.Refresh());
            network.Width = 56;
            if (Vertical) network.Width = IconSize;
            else network.MinWidth = 56;
            network.Content = _network;
            _items.Children.Add(network);
            UpdateNetwork();
        }
        var settings = PictureButton(BrandIcons.Settings, _app.T("Settings", "الإعدادات"), (_, _) => _app.ShowSettings());
        settings.ContextMenu = ContextMenu;
        _items.Children.Add(settings);
    }

    private string AllAppsTitle => Services.ShortcutActions.Tip("launcher", "HotkeysAllApps",
        Services.UiText.Get("HotkeysAllAppsPlain"), _app.FeaturePreferences.Current);

    /// <summary>The All apps button names its keys, so a recording renames it: no other change rebuilds it.</summary>
    private void ShowShortcutTips(object? sender, EventArgs e)
    {
        if (_allApps is null) return;
        var title = AllAppsTitle;
        _allApps.ToolTip = title;
        AutomationProperties.SetName(_allApps, title);
    }

    /// <summary>The All Apps button with the same picture as the full dock.</summary>
    private Button AllAppsButton()
    {
        var title = AllAppsTitle;
        var (picture, classic) = SystemIcons.Resolve(SystemIcon.Apps, _iconChoices.Icons, _iconChoices.Pack);
        var button = _allApps = PictureButton(picture, title, (_, _) => AppGridWindow.Toggle());
        var shortcuts = AppGridWindow.DockShortcutMenu();
        shortcuts.Opened += (_, _) => TrackMenu(shortcuts);
        button.ContextMenu = shortcuts;
        if (classic && button.Content is Image art) art.Width = art.Height = IconSize - 6; // the classic picture is its own tile
        return button;
    }

    private (IReadOnlyDictionary<string, string>?, bool, AppTheme) IconChoices =>
        (_app.FeaturePreferences.Current.CustomIcons, _app.FeaturePreferences.Current.MacIconPack, ThemeManager.CurrentTheme);

    /// <summary>Another icon chosen in Settings, or the other theme (the pictures have a light and a dark version): new buttons with their running marks.</summary>
    private void IconChoicesChanged(object? sender, EventArgs e)
    {
        if (_baseButtons == 0 || _iconChoices == IconChoices) return;
        MacIconPack.Enabled = _app.FeaturePreferences.Current.MacIconPack;
        _baseButtons = 0;
        RefreshItems();
    }

    private string Label(Pin pin) => pin.Name switch
    {
        "File Explorer" => _app.T(pin.Name, "مستكشف الملفات"),
        "Notepad" => _app.T(pin.Name, "المفكرة"),
        _ => pin.Name
    };

    private Button ActionButton(string glyph, string label, RoutedEventHandler click)
    {
        var button = new Button
        {
            Width = IconSize, Height = IconSize, ToolTip = label, Cursor = Cursors.Hand,
            Style = (Style)_app.FindResource("CompactDockButton"), Padding = new(3),
            Content = new TextBlock { Text = glyph, FontFamily = new("Segoe MDL2 Assets"), FontSize = IconSize * .42 },
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(button, label);
        button.Click += click;
        return button;
    }

    /// <summary>A dock button showing a picture. The picture is never mirrored, also in the right-to-left Arabic layout.</summary>
    private Button PictureButton(ImageSource picture, string label, RoutedEventHandler click)
    {
        var button = ActionButton("", label, click);
        button.Content = new Image { Source = picture, Width = IconSize * .61, Height = IconSize * .61, FlowDirection = FlowDirection.LeftToRight };
        return button;
    }

    private void UpdateNetwork()
    {
        if (_network is null) return;
        _network.Text = _app.Internet.Value > 0 ? $"{_app.Internet.Value} ms" : "0 ms";
        _network.Foreground = _app.Internet.Value > 0 && !SystemParameters.HighContrast ? Positive : Foreground;
    }

    /// <summary>Draws the running mark the user chose (the same styles as the main dock) in a box of fixed height, so nothing moves when apps open or close.</summary>
    private void ApplyIndicator(Border box, int windows)
    {
        var style = DockLayoutKit.Safe(Prefs.RunningIndicator);
        var marks = DockLayoutKit.Marks(style, windows > 0, windows);
        // Every window change refreshes every icon: when nothing about this mark changed, leave it (no new boxes, no new layout).
        var signature = (style, marks, Vertical, DockEdge, Active);
        if (box.Tag is { } shown && shown.Equals(signature)) return;
        box.Tag = signature;
        var (width, height) = DockLayoutKit.MarkSize(style);
        var panel = (StackPanel)box.Child;
        box.VerticalAlignment = DockEdge == Edge.Top ? VerticalAlignment.Top : Vertical ? VerticalAlignment.Center : VerticalAlignment.Bottom;
        box.HorizontalAlignment = DockEdge == Edge.Left ? HorizontalAlignment.Left : DockEdge == Edge.Right ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        panel.Orientation = Vertical ? Orientation.Vertical : Orientation.Horizontal;
        panel.Children.Clear();
        for (var i = 0; i < marks; i++)
            panel.Children.Add(new Border
            {
                Width = Vertical ? height : width,
                Height = Vertical ? width : height,
                CornerRadius = new(2),
                Margin = Vertical ? new(0, 1, 0, 1) : new(1, 0, 1, 0),
                Background = Active,
                VerticalAlignment = VerticalAlignment.Bottom
            });
        box.Background = DockLayoutKit.HasHalo(style) && marks > 0 ? HaloBrush : Brushes.Transparent;
        box.CornerRadius = new(4);
        box.Width = Vertical ? 7 : DockLayoutKit.HasHalo(style) ? 18 : double.NaN;
        box.Height = Vertical ? DockLayoutKit.HasHalo(style) ? 18 : double.NaN : 7;
    }

    private static readonly Brush HaloBrush = new SolidColorBrush(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF));

    private bool RunClickAction(Pin pin, MouseButton button)
    {
        var action = DockClickActions.Resolve(_app.Prefs, button, Keyboard.Modifiers);
        return action != ClickAction.Normal && DockClickActions.Run(_app, action, pin.Target, null,
            () => Windows(pin).Select(w => w.Handle).ToList(), message =>
            {
                using var box = UiWatchdog.Doing(UiWork.Unnoted); // it runs its own message loop: the launch is over
                GlassDialog.Confirm(Label(pin), message, UiText.Get("ClickOk"), UiText.Get("ClickOk"), defaultYes: true);
            });
    }

    private void InvokeApp(Pin pin)
    {
        using var busy = UiWatchdog.Doing(UiWork.Launch);
        var foreground = _pressedForeground;
        _pressedForeground = 0;
        var windows = Windows(pin).ToArray();
        var window = windows.FirstOrDefault(w => w.Handle == foreground) ?? windows.FirstOrDefault();
        if (window is null) { Launch(pin.Target); return; }
        var animate = Prefs.Genie && SystemParameters.ClientAreaAnimation;
        if (animate && !NativeWindowTracker.IsElevated(window.Handle) && GetGenieTarget(window.Handle) is { } target)
        {
            if (NativeWindowTracker.GetMinimizeTarget(window.Handle, pin.Target, foreground) is var minimize && minimize != 0
                && _app.Genie.TryMinimize(minimize, target)) return;
            if (NativeWindowTracker.IsMinimized(window.Handle) &&
                _app.Genie.TryRestore(window.Handle, target, NativeWindowTracker.Activate)) return;
        }
        NativeWindowTracker.ToggleActivation(window.Handle, pin.Target, foreground == 0 ? null : foreground);
    }

    internal Rect? GetGenieTarget(nint hwnd)
    {
        if (_collapsed || !IsVisible) return null;
        var path = NativeWindowTracker.ExecutablePathOf(hwnd);
        var button = _buttons.FirstOrDefault(b => SameApp(b.App.Target, path)).Button;
        if (button is null || !button.IsVisible || button.ActualWidth <= 0) return null;
        var point = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), _scroll);
        if (!new Rect(_scroll.RenderSize).Contains(point)) return null;
        return new Rect(button.PointToScreen(new Point(0, 0)), button.PointToScreen(new Point(button.ActualWidth, button.ActualHeight)));
    }

    internal static Brush ColorBrush(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)).GetAsFrozen() as Brush
        ?? Brushes.Transparent;
}
