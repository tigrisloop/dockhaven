using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Dockhaven.DesktopWidgets;

/// <summary>
/// One desktop widget in its own small window. The window is owned by the desktop (Progman), so it
/// sits just above the wallpaper, under every app window, and survives "Show desktop". It never
/// takes focus unless a text box inside it is clicked. Drag anywhere that is not a control to move it.
/// </summary>
internal sealed class DeskWidgetWindow : Window, IDeskHost
{
    public const double Shadow = 16;
    private readonly DeskWidgetManager _manager;
    private readonly DeskCardFace _face = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private NativePoint? _press;
    private Point _pressPosition;
    private bool _dragging;
    private bool _resizing;
    private bool _allowActivate;
    private bool _inFront;
    private readonly Viewbox _viewport;
    private double _scale = 1;
    internal const double MinScale = 0.75;
    internal const double MaxScale = 2;

    public DeskItem Item { get; }
    public DeskWidget Widget { get; }
    public DeskKind Kind { get; }
    public nint Handle { get; private set; }
    public bool IsLive { get; private set; }
    public bool ClosingByManager { get; set; }

    public DeskWidgetWindow(DeskWidgetManager manager, DeskItem item, DeskKind kind)
    {
        Dockhaven.Services.MinimizeGuard.Watch(this, () => { AttachToDesktop(); RestorePosition(); });
        _manager = manager;
        Item = item;
        Kind = kind;
        Widget = kind.Create();
        Widget.Host = this;

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Title = "Dockhaven Desktop Widget";
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        Language = Dockhaven.Services.UiText.ContentLanguage;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

        _face.Root.Margin = new Thickness(Shadow);
        var canvas = new Grid();
        canvas.Children.Add(_face.Root);
        var hitTarget = new FrameworkElementFactory(typeof(Border));
        hitTarget.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var grip = new Thumb
        {
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, Shadow + 7, Shadow + 7), Width = 22, Height = 22,
            Cursor = Cursors.SizeNWSE, ToolTip = Dockhaven.Services.UiText.Get("DeskResize"),
            Template = new ControlTemplate(typeof(Thumb))
            {
                VisualTree = hitTarget
            }
        };
        System.Windows.Automation.AutomationProperties.SetName(grip, (string)grip.ToolTip);
        canvas.Children.Add(grip);
        canvas.MouseEnter += (_, _) => grip.Background = Brushes.White;
        canvas.MouseLeave += (_, _) => grip.Background = Brushes.Transparent;
        // The diagonal sits inside the hit target without covering the widget's content.
        var mark = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 0,7 L 7,0 M 4,7 L 7,4"), StrokeThickness = 1.3,
            IsHitTestVisible = false, Width = 8, Height = 8,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, Shadow + 10, Shadow + 10)
        };
        mark.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,
            new System.Windows.Data.Binding(nameof(Control.Background)) { Source = grip });
        grip.Background = Brushes.Transparent;
        canvas.Children.Add(mark);
        NativePoint resizeStart = default;
        Point resizeAnchor = default;
        double resizeScale = 1, resizeDpi = 1;
        grip.DragStarted += (_, _) =>
        {
            if (!GetCursorPos(out resizeStart)) { grip.CancelDrag(); return; }
            _resizing = true;
            resizeAnchor = Bounds.Location;
            resizeScale = _scale;
            resizeDpi = DpiScale();
        };
        grip.DragDelta += (_, _) =>
        {
            if (!_resizing || !GetCursorPos(out var cursor)) return;
            var size = Desk.Dimensions(Item.Size);
            var delta = new Vector(cursor.X - resizeStart.X, cursor.Y - resizeStart.Y);
            var diagonal = new Vector(size.Width, size.Height) * resizeDpi;
            SetScale(Math.Clamp(resizeScale + (delta * diagonal) / diagonal.LengthSquared, MinScale, MaxScale));
            MoveTo(resizeAnchor);
        };
        grip.DragCompleted += (_, e) =>
        {
            if (!_resizing) return;
            _resizing = false;
            if (!e.Canceled) Item.Scale = _scale;
            _manager.KeepOnScreen(this, resizeAnchor);
            Save();
        };
        _viewport = new Viewbox { Child = canvas };
        Content = _viewport;
        ApplySize();
        SetScale(Item.Scale);

        Left = (item.PixelPosition ? item.X / SystemScale : item.X) - Shadow;
        Top = (item.PixelPosition ? item.Y / SystemScale : item.Y) - Shadow;
        // The glass shows the wallpaper behind the card, also while it is being dragged.
        LocationChanged += (_, _) => PlaceGlass();
        // Placed before the window had its place (Left/Top not set yet): place it again once it is on screen.
        SourceInitialized += (_, _) => PlaceGlass();
        IsVisibleChanged += (_, _) => { if (IsVisible) PlaceGlass(); };

        _timer.Tick += (_, _) => Widget.Tick();
        PreviewMouseLeftButtonDown += OnPress;
        PreviewMouseMove += OnMove;
        PreviewMouseLeftButtonUp += OnRelease;
        LostMouseCapture += (_, e) => { if (ReferenceEquals(e.OriginalSource, this) && _dragging) EndDrag(); };
        MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            ShowMenu();
        };
        Deactivated += (_, _) =>
        {
            _allowActivate = false;
            DropBack();
        };
        Rebuild();
    }

    private bool _coverHooked;

    /// <summary>A widget that paints the whole card (music with a cover) gets a card without glass under it.</summary>
    private void CoverFace()
    {
        if (!_coverHooked)
        {
            _coverHooked = true;
            Widget.CoversChanged += CoverFace;
        }
        if (_face.Covered == Widget.Covers) return;
        _face.Covered = Widget.Covers;
        _face.Apply();
    }

    private void ApplySize()
    {
        // Strips are short; keep their content from touching the edges but use the height.
        _face.SetSize(Desk.Dimensions(Item.Size), Desk.Padding(Item.Size), Widget.Bare);
        SetScale(_scale);
        PlaceGlass();
    }

    internal void SetScale(double scale)
    {
        _scale = double.IsFinite(scale) && scale > 0 ? Math.Min(scale, MaxScale) : 1;
        var size = Desk.Dimensions(Item.Size);
        _viewport.Width = (size.Width + 2 * Shadow) * _scale;
        _viewport.Height = (size.Height + 2 * Shadow) * _scale;
        PlaceGlass();
    }

    private void PlaceGlass()
    {
        if (Handle == 0) return;
        var b = Bounds;
        var scale = SystemScale;
        _face.Place(new Rect(b.X / scale, b.Y / scale, b.Width / scale, b.Height / scale));
    }

    /// <summary>The wallpaper or the glass setting changed.</summary>
    public void RefreshGlass()
    {
        _face.Apply();
        PlaceGlass();
    }

    public void Rebuild()
    {
        _face.Card.Child = Widget.Build();
        CoverFace();
        if (IsLive) Widget.Tick();
    }

    public void Save() => _manager.Save();

    /// <summary>Starts (visible) or pauses (covered by a window) the widget's timers and data feeds.</summary>
    public void SetLive(bool live)
    {
        if (IsLive == live) return;
        IsLive = live;
        if (live)
        {
            Widget.Attach();
            Widget.Tick();
            if (Widget.Interval is { } interval)
            {
                _timer.Interval = interval;
                _timer.Start();
            }
        }
        else
        {
            _timer.Stop();
            Widget.Detach();
        }
    }

    /// <summary>The widget's tick interval changed (a stopwatch started running).</summary>
    public void RestartTimer()
    {
        _timer.Stop();
        if (IsLive && Widget.Interval is { } interval)
        {
            _timer.Interval = interval;
            _timer.Start();
        }
    }

    public void ChangeSize(DeskSize size)
    {
        if (Item.Size == size) return;
        Item.Size = size;
        Item.Scale = 1;
        ApplySize();
        Rebuild();
        _manager.KeepOnScreen(this);
        Save();
    }

    // Screen coordinates stay in physical pixels as the window crosses monitors with different DPI.
    internal Rect Bounds
    {
        get
        {
            var screen = Displays.Bounds(Handle);
            var offset = Shadow * _scale * DpiScale();
            var size = Desk.Dimensions(Item.Size);
            return new Rect(screen.X + offset, screen.Y + offset, size.Width * _scale * DpiScale(), size.Height * _scale * DpiScale());
        }
    }

    internal bool IsMoving => _dragging || _resizing;

    public void FocusInput(IInputElement element)
    {
        _allowActivate = true;
        if (Handle != 0) SetForegroundWindow(Handle);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Keyboard.Focus(element));
    }

    /// <summary>A new note: in front of the apps, with the caret in it, until the focus goes elsewhere.</summary>
    internal void TypeInFront()
    {
        if (Widget is not Kinds.NotesWidget note || Handle == 0) return;
        _inFront = true;
        if (!IsVisible) Show();
        // The desktop owns the window; on its own it can stand above the apps without taking the desktop along.
        SetWindowLongPtr(Handle, GwlpHwndParent, 0);
        Topmost = true;
        note.Edit();
        // Windows can refuse the focus (an open menu, say). Without it no "focus lost" ever comes, so the note must not stay on top.
        if (GetForegroundWindow() != Handle) Topmost = false;
    }

    private void DropBack()
    {
        if (!_inFront) return;
        _inFront = false;
        Topmost = false;
        AttachToDesktop();
        SetWindowPos(Handle, HwndBottom, 0, 0, 0, 0, 0x0013 /* no size, no move, no activation */);
        // Closing by the manager deactivates too, and a closing window cannot be hidden.
        if (_manager.Hidden && !ClosingByManager) Hide();
    }

    private void ShowMenu()
    {
        var menu = new ContextMenu { PlacementTarget = this, Placement = PlacementMode.MousePoint, FlowDirection = Dockhaven.Services.UiText.Current.FlowDirection };
        var title = new MenuItem { Header = Kind.Name, IsEnabled = false };
        if (Application.Current.TryFindResource("MenuSectionHeading") is Style heading) title.Style = heading;
        menu.Items.Add(title);
        var sizes = Entry("Boyut", "Size", "الحجم", "IconMaximize");
        foreach (var size in Kind.Sizes)
        {
            var entry = new MenuItem { Header = Desk.SizeName(size), IsChecked = size == Item.Size };
            entry.Click += (_, _) => ChangeSize(size);
            sizes.Items.Add(entry);
        }
        sizes.Items.Add(new Separator());
        var smaller = Entry("Küçült", "Shrink", "تصغير", null);
        smaller.IsEnabled = _scale > MinScale;
        smaller.Click += (_, _) => ResizeBy(-0.1);
        sizes.Items.Add(smaller);
        var larger = Entry("Büyüt", "Enlarge", "تكبير", null);
        larger.IsEnabled = _scale < MaxScale;
        larger.Click += (_, _) => ResizeBy(0.1);
        sizes.Items.Add(larger);
        menu.Items.Add(sizes);
        if (CanTurn)
        {
            // Lying (wide) or standing (tall): the widget turns in place and keeps its last wide size for the way back.
            var turn = Entry("Yön", "Orientation", "الاتجاه", null);
            var wide = new MenuItem { Header = Desk.L("Yatay", "Landscape", "أفقي"), IsChecked = Item.Size != DeskSize.Tall };
            wide.Click += (_, _) => Turn(false);
            var tall = new MenuItem { Header = Desk.L("Dikey", "Portrait", "عمودي"), IsChecked = Item.Size == DeskSize.Tall };
            tall.Click += (_, _) => Turn(true);
            turn.Items.Add(wide);
            turn.Items.Add(tall);
            menu.Items.Add(turn);
        }
        Widget.AddMenuItems(menu);
        menu.Items.Add(new Separator());
        var glass = Entry("Cam görünüm", "Glass look", "المظهر الزجاجي", null);
        glass.IsChecked = _manager.Glass;
        glass.Click += (_, _) => _manager.SetGlass(!_manager.Glass);
        menu.Items.Add(glass);
        var snap = Entry("Hizalama (yapışma)", "Snap to neighbours", "المحاذاة مع الأدوات المجاورة", null);
        snap.IsChecked = _manager.SnapEnabled;
        snap.Click += (_, _) => _manager.SetSnap(!_manager.SnapEnabled);
        menu.Items.Add(snap);
        var add = Entry("Widget ekle…", "Add widget…", "إضافة أداة…", "IconPlus");
        add.Click += (_, _) => _manager.ShowGallery();
        menu.Items.Add(add);
        var remove = Entry("Masaüstünden kaldır", "Remove from desktop", "إزالة من سطح المكتب", "IconTrash");
        if (Application.Current.TryFindResource("DestructiveMenuItem") is Style destructive) remove.Style = destructive;
        remove.Click += (_, _) => _manager.Remove(this);
        menu.Items.Add(remove);
        menu.IsOpen = true;
    }

    private bool CanTurn => Kind.Sizes.Contains(DeskSize.Tall) && Kind.Sizes.Any(s => s is DeskSize.Strip or DeskSize.Medium or DeskSize.Large);

    private void ResizeBy(double delta)
    {
        Item.Scale = Math.Clamp(_scale + delta, MinScale, MaxScale);
        _manager.KeepOnScreen(this);
        Save();
    }

    public void Turn(bool upright)
    {
        if (upright == (Item.Size == DeskSize.Tall)) return;
        if (upright)
        {
            Item.Options["wide"] = Item.Size.ToString();
            ChangeSize(DeskSize.Tall);
            return;
        }
        var back = Item.Options.TryGetValue("wide", out var stored) && Enum.TryParse<DeskSize>(stored, out var size) && size != DeskSize.Tall && Kind.Sizes.Contains(size)
            ? size
            : Kind.Sizes.Contains(DeskSize.Medium) ? DeskSize.Medium : Kind.Sizes.Contains(DeskSize.Strip) ? DeskSize.Strip : Kind.DefaultSize;
        ChangeSize(back);
    }

    private static MenuItem Entry(string tr, string en, string ar, string? icon)
    {
        var item = new MenuItem { Header = Desk.L(tr, en, ar) };
        if (icon is not null && Application.Current.TryFindResource(icon) is Geometry geometry) item.Icon = geometry;
        return item;
    }

    private void OnPress(object sender, MouseButtonEventArgs e)
    {
        if (IsInteractive(e.OriginalSource as DependencyObject) || !GetCursorPos(out var cursor)) return;
        _press = cursor;
        _pressPosition = Bounds.Location;
        _dragging = false;
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_press is not { } press) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndDrag();
            return;
        }
        if (!GetCursorPos(out var cursor)) return;
        var dx = cursor.X - press.X;
        var dy = cursor.Y - press.Y;
        if (!_dragging)
        {
            if (Math.Abs(dx) < 5 && Math.Abs(dy) < 5) return;
            _dragging = true;
            CaptureMouse();
            Opacity = 0.88;
        }
        MoveTo(new Point(_pressPosition.X + dx, _pressPosition.Y + dy));
    }

    private void OnRelease(object sender, MouseButtonEventArgs e)
    {
        if (_dragging) e.Handled = true;
        EndDrag();
    }

    private void EndDrag()
    {
        var moved = _dragging;
        _press = null;
        _dragging = false;
        if (!moved) return;
        ReleaseMouseCapture();
        Opacity = 1;
        _manager.KeepOnScreen(this, _manager.Snap(this));
    }

    public void MoveTo(Point position)
    {
        var shadow = Shadow * _scale * DpiScale();
        SetWindowPos(Handle, 0, (int)Math.Round(position.X - shadow), (int)Math.Round(position.Y - shadow), 0, 0, 0x0015);
        PlaceGlass();
    }

    internal void RestorePosition()
    {
        if (Item.PixelPosition) MoveTo(new Point(Item.X, Item.Y));
    }

    private static bool IsInteractive(DependencyObject? node)
    {
        while (node is not null and not Window)
        {
            if (node is DeskButton { MovesWidget: false } or ButtonBase or System.Windows.Controls.Primitives.TextBoxBase or Slider or Thumb or ScrollBar or ComboBox) return true;
            node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        }
        return false;
    }

    internal double DpiScale() => Handle == 0 ? SystemScale : Math.Max(96, Displays.GetDpiForWindow(Handle)) / 96d;
    internal static double SystemScale => GetDpiForSystem() / 96d;

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (IsVisible && !IsMoving) _manager.KeepOnScreen(this);
            PlaceGlass();
        });
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (PresentationSource.FromVisual(this) is not HwndSource source) return;
        Handle = source.Handle;
        source.AddHook(WindowProc);
        var style = GetWindowLongPtr(Handle, GwlExStyle).ToInt64();
        SetWindowLongPtr(Handle, GwlExStyle, new nint((style | WsExToolWindow | WsExNoActivate) & ~WsExAppWindow));
        AttachToDesktop();
    }

    /// <summary>Owned by the desktop window: above the wallpaper, below apps, kept by Win+D.</summary>
    public void AttachToDesktop()
    {
        var progman = FindWindow("Progman", null);
        if (Handle != 0 && progman != 0 && !_inFront) SetWindowLongPtr(Handle, GwlpHwndParent, progman);
    }

    private IntPtr WindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmMouseActivate = 0x0021;
        const int WmWindowPosChanging = 0x0046;
        const int MaNoActivate = 3;
        if (message == WmMouseActivate && !_allowActivate)
        {
            handled = true;
            return new IntPtr(MaNoActivate);
        }
        if (message == WmWindowPosChanging && !_inFront)
        {
            // Stay at the bottom of the z-order: clicks or activation must not lift the widget over apps.
            var pos = Marshal.PtrToStructure<WindowPos>(lParam);
            if ((pos.Flags & SwpNoZOrder) == 0)
            {
                pos.InsertAfter = HwndBottom;
                Marshal.StructureToPtr(pos, lParam, false);
            }
        }
        return IntPtr.Zero;
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        if (IsLive) Widget.Detach();
        IsLive = false;
        Widget.Dispose();
        base.OnClosed(e);
        if (!ClosingByManager) _manager.WindowLost(this);
    }

    private const int GwlExStyle = -20;
    private const int GwlpHwndParent = -8;
    private const long WsExToolWindow = 0x00000080;
    private const long WsExNoActivate = 0x08000000;
    private const long WsExAppWindow = 0x00040000;
    private const uint SwpNoZOrder = 0x0004;
    private static readonly IntPtr HwndBottom = new(1);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public IntPtr Window;
        public IntPtr InsertAfter;
        public int X, Y, Width, Height;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string className, string? windowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
