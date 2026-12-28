using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>
/// One picture-in-picture window: a live DWM thumbnail of another window, always on top, never taking the focus by itself.
/// The thumbnail is drawn by Windows over this window; it is dropped while there is nothing to show, and the note under it says why.
/// </summary>
internal sealed class PipWindow : Window, IPipView
{
    private const int ExStyle = -20;
    private const long ClickThroughStyle = 0x20, ToolStyle = 0x80, LayeredStyle = 0x80000;
    internal const int LeastAlpha = 20;

    private readonly TextBlock _note = new()
    {
        Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8)
    };
    private nint _handle, _thumbnail;
    private PipState _state = PipState.Live;
    private (int Width, int Height) _shape; // the picture's size the window was last sized for
    private Rect? _area;
    private int _alpha = 100;
    private bool _clickThrough, _closed, _dragging, _queued;

    public nint Source { get; }
    public PipCorner Corner { get; private set; }
    public event Action? Gone;
    internal bool HasPicture => _thumbnail != 0;
    /// <summary>The person has dragged it: a change of the display leaves it where it is.</summary>
    internal bool Dragged;
    internal Action<nint, Int32Rect> Mover = static (window, area) => Displays.Move(window, area);
    internal string Note => _note.Visibility == Visibility.Visible ? _note.Text : "";

    public bool ClickThrough
    {
        get => _clickThrough;
        set
        {
            _clickThrough = value;
            Restyle();
        }
    }

    public int Alpha
    {
        get => _alpha;
        set
        {
            _alpha = Math.Clamp(value, LeastAlpha, 100);
            Restyle();
        }
    }

    public Rect? Area
    {
        get => _area;
        set
        {
            _area = value;
            Render();
        }
    }

    internal PipWindow(nint source, string title, PipCorner corner, Action<ContextMenu> fill)
    {
        Source = source;
        Corner = corner;
        Title = title;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = new SolidColorBrush(Color.FromRgb(0x18, 0x1A, 0x1E));
        AutomationProperties.SetName(this, UiText.Format("Pip_Name", title));
        // Focusable, so that the menu key and Shift+F10 open the menu once a click has activated the window.
        var surface = new Grid { Background = Brushes.Transparent, Focusable = true, FocusVisualStyle = null, ContextMenu = new ContextMenu() };
        surface.Children.Add(_note);
        Content = surface;
        surface.ContextMenuOpening += (_, _) =>
        {
            surface.ContextMenu.Items.Clear();
            fill(surface.ContextMenu);
        };
        Activated += (_, _) => surface.Focus();
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) Drag(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        SizeChanged += (_, _) => Draw();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Draw);
        IsVisibleChanged += (_, _) => Render();
        SourceInitialized += (_, _) =>
        {
            _handle = new WindowInteropHelper(this).Handle;
            SetWindowSubclass(_handle, KeepLayered, 1, 0);
            HwndSource.FromHwnd(_handle)!.AddHook(Hear);
            Restyle();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            DropPicture();
            Gone?.Invoke();
        };
        MinimizeGuard.Watch(this);
    }

    string IPipView.Title => Title;

    /// <summary>Makes the window's handle and asks Windows for the picture; false when it gives none.</summary>
    internal bool Prepare()
    {
        _handle = new WindowInteropHelper(this).EnsureHandle();
        return Register();
    }

    public void Update(PipState state)
    {
        if (_closed) return;
        _state = state;
        Render();
        if (!IsVisible) Show();
    }

    public void MoveTo(PipCorner corner)
    {
        Corner = corner;
        Dragged = false;
        if (Work() is not { } area) return;
        var bounds = Displays.Bounds(_handle);
        Mover(_handle, PipGeometry.Place(area.Work, corner, bounds.Width, bounds.Height, area.Scale));
    }

    /// <summary>A click moves nothing; only a picture that was really moved stops following its corner.</summary>
    private void Drag()
    {
        var before = Displays.Bounds(_handle);
        _dragging = true;
        DragMove(); // returns when the button is let go
        _dragging = false;
        if (Displays.Bounds(_handle) != before) Dragged = true;
    }

    /// <summary>A display or its work area changed: looked at once the message and what else is waiting are handled.</summary>
    private nint Hear(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        var changed = message is 0x007E /* WM_DISPLAYCHANGE */ or 0x02E0 /* WM_DPICHANGED */
            || message == 0x001A /* WM_SETTINGCHANGE */ && wParam == 0x002F /* SPI_SETWORKAREA */;
        // Not during a drag: it crosses displays, and the picture is in the person's hand.
        if (changed && !_queued && !_dragging)
        {
            _queued = true;
            Dispatcher.BeginInvoke(Settle);
        }
        return 0;
    }

    private void Settle()
    {
        _queued = false;
        if (_closed || _shape == default || Work() is not { } area) return;
        var (width, height) = PipGeometry.Size(_shape.Width, _shape.Height, area.Work, area.Scale);
        Mover(_handle, PipGeometry.After(Displays.Bounds(_handle), area.Work, Corner, width, height, area.Scale, Dragged));
    }

    private void Render()
    {
        if (_closed || _handle == 0) return;
        _note.Text = _state switch
        {
            PipState.Minimized => UiText.Get("Pip_Minimized"),
            PipState.Hidden => UiText.Get("Pip_Hidden"),
            _ => ""
        };
        _note.Visibility = _note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Size();
        if (_state == PipState.Live && IsVisible) Draw();
        else DropPicture();
    }

    /// <summary>The part of the source to show, as shares of its rectangle.</summary>
    private Rect Shown()
    {
        var bounds = Displays.Bounds(Source);
        var visible = Displays.VisibleBounds(Source);
        return _area ?? PipGeometry.Share(visible, bounds, visible) ?? new Rect(0, 0, 1, 1);
    }

    /// <summary>Gives the window the picture's shape: in its corner the first time, later with the same edges at the border.</summary>
    private void Size()
    {
        if (Work() is not { } area) return;
        var first = _shape == default;
        var shape = first ? (Width: 16 * 100, Height: 9 * 100) : _shape;
        // A minimized window stands far off the screen with a size of no meaning.
        if (_state is PipState.Live or PipState.Asleep)
        {
            var bounds = Displays.Bounds(Source);
            var share = Shown();
            if (!bounds.IsEmpty) shape = ((int)Math.Round(share.Width * bounds.Width), (int)Math.Round(share.Height * bounds.Height));
        }
        if (shape == _shape) return;
        _shape = shape;
        var (width, height) = PipGeometry.Size(shape.Width, shape.Height, area.Work, area.Scale);
        // First onto that display, then the size: coming from a display with another scale, Windows resizes the window on the way.
        if (first) Mover(_handle, new Int32Rect(area.Work.X + area.Work.Width / 2, area.Work.Y + area.Work.Height / 2, 1, 1));
        Mover(_handle, first ? PipGeometry.Place(area.Work, Corner, width, height, area.Scale)
            : PipGeometry.Resize(Displays.Bounds(_handle), area.Work, width, height));
    }

    /// <summary>The work area and scale of the display the window is on; before it has a place, of the source's display.</summary>
    private (Int32Rect Work, double Scale)? Work()
    {
        var monitor = Displays.MonitorFromWindow(_shape == default ? Source : _handle, 2 /* nearest */);
        if (!Displays.TryGetAreas(monitor, out _, out var work)) return null;
        return (work, Displays.DpiAt(work.X + work.Width / 2, work.Y + work.Height / 2) / 96.0);
    }

    private bool Register()
    {
        if (_thumbnail != 0) return true;
        if (DwmRegisterThumbnail(_handle, Source, out _thumbnail) == 0) return true;
        _thumbnail = 0;
        return false;
    }

    private void Draw()
    {
        if (_closed || _state != PipState.Live || !IsVisible || !Register()) return;
        if (DwmQueryThumbnailSourceSize(_thumbnail, out var size) != 0 || !GetClientRect(_handle, out var client)) return;
        var source = PipGeometry.Source(Shown(), Displays.Bounds(Source), Displays.VisibleBounds(Source), size.Width);
        var target = PipGeometry.Fit(_shape.Width, _shape.Height, client.Right, client.Bottom);
        var properties = new Thumbnail
        {
            Flags = 0x1 | 0x2 | 0x4 | 0x8 /* destination, source, opacity, visible */,
            Destination = new() { Left = target.X, Top = target.Y, Right = target.X + target.Width, Bottom = target.Y + target.Height },
            From = new() { Left = source.X, Top = source.Y, Right = source.X + source.Width, Bottom = source.Y + source.Height },
            Opacity = 255,
            Visible = true
        };
        DwmUpdateThumbnailProperties(_thumbnail, ref properties);
    }

    private void DropPicture()
    {
        if (_thumbnail != 0) DwmUnregisterThumbnail(_thumbnail);
        _thumbnail = 0;
    }

    /// <summary>A layered window: the only kind that can be see-through as a whole and let clicks pass to another program.</summary>
    private void Restyle()
    {
        if (_handle == 0) return;
        var style = GetWindowLongPtr(_handle, ExStyle).ToInt64() | ToolStyle | LayeredStyle;
        style = _clickThrough ? style | ClickThroughStyle : style & ~ClickThroughStyle;
        SetWindowLongPtr(_handle, ExStyle, (nint)style);
        SetLayeredWindowAttributes(_handle, 0, (byte)Math.Round(_alpha * 2.55), 0x2 /* LWA_ALPHA */);
    }

    /// <summary>
    /// WPF takes the layered style off a window without per-pixel transparency (which would hide the thumbnail), inside its own
    /// window procedure: a subclass sees the change after it and puts the style back. Kept in a field for Windows to call.
    /// </summary>
    private static readonly SubclassProc KeepLayered = (window, message, wParam, lParam, id, _) =>
    {
        var result = DefSubclassProc(window, message, wParam, lParam);
        if (message == 0x007C /* WM_STYLECHANGING */ && (int)wParam == ExStyle)
            Marshal.WriteInt32(lParam, 4 /* STYLESTRUCT.styleNew */, Marshal.ReadInt32(lParam, 4) | (int)LayeredStyle);
        else if (message == 0x0082 /* WM_NCDESTROY */) RemoveWindowSubclass(window, KeepLayered!, id);
        return result;
    };

    private delegate nint SubclassProc(nint window, uint message, nint wParam, nint lParam, nuint id, nuint data);
    [DllImport("comctl32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowSubclass(nint window, SubclassProc proc, nuint id, nuint data);
    [DllImport("comctl32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool RemoveWindowSubclass(nint window, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint window, uint message, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Pixels { public int Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Thumbnail
    {
        public uint Flags;
        public Box Destination;
        public Box From;
        public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible;
        [MarshalAs(UnmanagedType.Bool)] public bool ClientAreaOnly;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(nint destination, nint source, out nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(nint thumbnail, ref Thumbnail properties);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(nint thumbnail, out Pixels size);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetClientRect(nint window, out Box rect);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
}
