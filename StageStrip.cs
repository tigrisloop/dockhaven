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
/// The strip of Stage mode: a plain (not see-through, since Windows does not draw thumbnails on those) window on one edge with a live
/// DWM thumbnail of each waiting window. A click swaps that window onto the stage; dragging it onto the stage adds it to the group.
/// </summary>
internal sealed class StageStrip : Window
{
    private readonly Int32Rect _strip, _stage;
    private readonly Int32Rect[] _slots;
    private readonly List<nint> _thumbnails = [];
    private readonly Action<int> _click;
    private readonly Action<int, int, int> _drop;
    private int _pressed = -1;
    private Point _pressPoint;

    internal StageStrip(Int32Rect strip, Int32Rect[] slots, IReadOnlyList<nint> windows, Action<int> click, Action<int, int, int> drop, Int32Rect stage)
    {
        _strip = strip; _slots = slots; _click = click; _drop = drop; _stage = stage;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Title = UiText.Get("StageStripName");
        AutomationProperties.SetName(this, UiText.Get("StageStripName"));
        WindowStartupLocation = WindowStartupLocation.Manual;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/Palettes/Dark.xaml", UriKind.Relative) });
        SetResourceReference(BackgroundProperty, "SurfacePopup");
        Left = strip.X; Top = strip.Y; Width = strip.Width; Height = strip.Height; // corrected to pixels after the handle exists
        var grid = new Canvas();
        for (var i = 0; i < slots.Length; i++)
        {
            var title = i < windows.Count ? Title_(windows[i]) : "";
            var frame = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Focusable = true, Cursor = Cursors.Hand, Tag = i, ToolTip = title };
            frame.SetResourceReference(Border.BorderBrushProperty, "WidgetTileStroke");
            AutomationProperties.SetName(frame, UiText.Format("StageSlotName", title));
            frame.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space && frame.Tag is int index) { _click(index); e.Handled = true; } };
            frame.GotKeyboardFocus += (_, _) => frame.BorderThickness = new Thickness(2);
            frame.LostKeyboardFocus += (_, _) => frame.BorderThickness = new Thickness(1);
            Canvas.SetLeft(frame, 0); Canvas.SetTop(frame, 0);
            grid.Children.Add(frame);
        }
        Content = grid;
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x08000000 | 0x00000080); // no activation, tool window: never in Alt+Tab
            SetWindowPos(handle, -1, strip.X, strip.Y, strip.Width, strip.Height, 0x0010);
            for (var i = 0; i < slots.Length && i < windows.Count; i++) Register(handle, windows[i], slots[i]);
        };
        MouseLeftButtonDown += OnDown;
        MouseLeftButtonUp += OnUp;
        Closed += (_, _) => { foreach (var thumbnail in _thumbnails) DwmUnregisterThumbnail(thumbnail); _thumbnails.Clear(); };
        Show();
    }

    private static string Title_(nint window)
    {
        var text = new System.Text.StringBuilder(256);
        return GetWindowText(window, text, 256) > 0 ? text.ToString() : "";
    }

    private void Register(nint destination, nint source, Int32Rect slot)
    {
        if (DwmRegisterThumbnail(destination, source, out var thumbnail) != 0 || thumbnail == 0) return;
        _thumbnails.Add(thumbnail);
        var local = new NativeRect(slot.X - _strip.X + 3, slot.Y - _strip.Y + 3, slot.X - _strip.X + slot.Width - 3, slot.Y - _strip.Y + slot.Height - 3);
        var props = new ThumbnailProperties { Flags = 0x1 | 0x4 | 0x8 | 0x10, Destination = local, Opacity = 255, Visible = true, SourceClientAreaOnly = false };
        DwmUpdateThumbnailProperties(thumbnail, ref props);
        // The WPF frame of this slot sits where the thumbnail is drawn.
        if (Content is Canvas canvas && canvas.Children.Count > _thumbnails.Count - 1 && canvas.Children[_thumbnails.Count - 1] is Border frame)
        {
            var scale = VisualTreeHelper.GetDpi(this);
            Canvas.SetLeft(frame, (slot.X - _strip.X) / scale.DpiScaleX); Canvas.SetTop(frame, (slot.Y - _strip.Y) / scale.DpiScaleY);
            frame.Width = slot.Width / scale.DpiScaleX; frame.Height = slot.Height / scale.DpiScaleY;
        }
    }

    private int SlotAt(Point point)
    {
        var scale = VisualTreeHelper.GetDpi(this);
        return StageLayout.HitSlot(_slots, (int)(point.X * scale.DpiScaleX) + _strip.X, (int)(point.Y * scale.DpiScaleY) + _strip.Y);
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = SlotAt(e.GetPosition(this));
        _pressPoint = PointToScreen(e.GetPosition(this));
        if (_pressed >= 0) CaptureMouse();
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        var index = _pressed;
        _pressed = -1;
        ReleaseMouseCapture();
        if (index < 0) return;
        var screen = PointToScreen(e.GetPosition(this));
        var moved = (screen - _pressPoint).Length;
        if (moved > 24 && StageLayout.Contains(_stage, (int)screen.X, (int)screen.Y)) _drop(index, (int)screen.X, (int)screen.Y);
        else if (SlotAt(e.GetPosition(this)) == index) _click(index);
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect(int left, int top, int right, int bottom) { public int Left = left, Top = top, Right = right, Bottom = bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ThumbnailProperties
    {
        public uint Flags;
        public NativeRect Destination, Source;
        public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible, SourceClientAreaOnly;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(nint destination, nint source, out nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(nint thumbnail, ref ThumbnailProperties properties);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(nint thumbnail);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, System.Text.StringBuilder text, int count);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint window, int index, int value);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
