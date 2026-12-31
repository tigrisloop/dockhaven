using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>
/// A capture held on top of the other windows: drag it or move it with the arrow keys; copy, save and close are on keys and in its
/// menu. It shows the picture it was given (blur and cover are already in its pixels), keeps it in memory only and lets it go when
/// closed.
/// </summary>
internal sealed class PinnedCaptureWindow : Window
{
    internal const int Limit = 8;
    private static readonly List<PinnedCaptureWindow> Open = [];
    private readonly CaptureTargets _to;
    private readonly int _width, _height;
    private readonly Image _image = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, FlowDirection = FlowDirection.LeftToRight };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Padding = new Thickness(8, 4, 8, 4) };
    private readonly Border _said = new() { VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed };
    private string? _saved;

    internal static IReadOnlyList<PinnedCaptureWindow> All => Open;

    /// <summary>Pins the picture and gives it the keyboard; false when <see cref="Limit"/> captures are pinned already.</summary>
    internal static bool Pin(BitmapSource picture, CaptureTargets to, bool keepable)
    {
        if (TryCreate(picture, to, keepable) is not { } pin) return false;
        pin.Show();
        pin.Activate();
        return true;
    }

    /// <summary>The window, not shown yet; null at the limit.</summary>
    internal static PinnedCaptureWindow? TryCreate(BitmapSource picture, CaptureTargets to, bool keepable = false) =>
        Open.Count < Limit ? new(picture, to) { Keepable = keepable } : null;

    internal static void CloseAll()
    {
        foreach (var pin in Open.ToArray()) pin.Close();
    }

    /// <summary>One pixel of the screen for one of the picture, made smaller in its own shape when that is more than <paramref name="most"/>.</summary>
    internal static Size Fit(int pixelWidth, int pixelHeight, double scale, Size most)
    {
        double width = pixelWidth / scale, height = pixelHeight / scale;
        var part = Math.Min(1, Math.Min(most.Width / width, most.Height / height));
        return new Size(width * part, height * part);
    }

    private PinnedCaptureWindow(BitmapSource picture, CaptureTargets to)
    {
        _to = to;
        _width = picture.PixelWidth;
        _height = picture.PixelHeight;
        _image.Source = picture;

        Title = UiText.Get("CapturePinTitle");
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        UseLayoutRounding = true;
        MinWidth = 96;
        MinHeight = 48;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/SettingsControls.xaml", UriKind.Relative) });
        SetResourceReference(BackgroundProperty, "SurfacePopup");
        SetResourceReference(ForegroundProperty, "TextPrimary");
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        Resize();

        var close = new Button
        {
            Content = Ui.Icon("IconClose", 12), ToolTip = $"{UiText.Get("Close")} (Esc)", Padding = new Thickness(5), Margin = new Thickness(4),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Opacity = 0
        };
        AutomationProperties.SetName(close, UiText.Get("Close"));
        close.Click += (_, _) => Close();
        _said.Child = _status;
        _said.SetResourceReference(Border.BackgroundProperty, "SurfacePopup");
        var frame = new Border { BorderThickness = new Thickness(1), Child = new Grid { Children = { _image, _said, close } } };
        frame.SetResourceReference(Border.BorderBrushProperty, "MenuDivider");

        Surface = new UserControl { Content = frame, Focusable = true, IsTabStop = true, FlowDirection = UiText.Current.FlowDirection, ContextMenu = Menu() };
        AutomationProperties.SetName(Surface, UiText.Get("CapturePinTitle"));
        AutomationProperties.SetHelpText(Surface, UiText.Get("CapturePinKeys"));
        Surface.MouseLeftButtonDown += (_, e) =>
        {
            Surface.Focus();
            if (e.ButtonState != MouseButtonState.Pressed) return;
            DragMove();
            Dragged();
        };
        void ShowClose() => close.Opacity = IsMouseOver || close.IsKeyboardFocused ? 1 : 0;
        MouseEnter += (_, _) => ShowClose();
        MouseLeave += (_, _) =>
        {
            ShowClose();
            _said.Visibility = Visibility.Collapsed;
        };
        close.GotKeyboardFocus += (_, _) => ShowClose();
        close.LostKeyboardFocus += (_, _) => ShowClose();
        Content = Surface;

        Loaded += (_, _) =>
        {
            // Each a step further on, so a new pin does not lie exactly on the last.
            var step = 24 * Math.Max(0, Open.IndexOf(this));
            Left += step;
            Top += step;
            Resize(place: true); // the display it opened on may be smaller than the main one
            Surface.Focus();
        };
        SourceInitialized += (_, _) => Resize();
        DpiChanged += (_, _) => Resize();
        PreviewKeyDown += (_, e) => { if (Command(e.Key, Keyboard.Modifiers)) e.Handled = true; };
        Closed += (_, _) =>
        {
            Open.Remove(this);
            _image.Source = null;
        };
        Open.Add(this);
    }

    /// <summary>Its capture may be kept by screenshot history; a new capture that shows a pin without this is not kept.</summary>
    internal bool Keepable { get; private init; }

    /// <summary>The picture as the keyboard and Narrator reach it.</summary>
    internal UserControl Surface { get; }

    /// <summary>The picture; null once the window is closed.</summary>
    internal BitmapSource? Shown => _image.Source as BitmapSource;

    internal FlowDirection PictureDirection => _image.FlowDirection;

    /// <summary>
    /// Sizes the pin for the display it is on. When that changes its size, or <paramref name="place"/> asks, it is also moved wholly
    /// onto that display; otherwise it stays where the person put it.
    /// </summary>
    internal void Resize(bool place = false)
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var area = SystemParameters.WorkArea; // the main display, until the window has a handle to ask with
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != 0 && Displays.TryGetAreas(Displays.MonitorFromWindow(handle, 2 /* nearest */), out _, out var work))
            area = new Rect(work.X / scale, work.Y / scale, work.Width / scale, work.Height / scale);
        var size = Fit(_width, _height, scale, new Size(area.Width * 0.8, area.Height * 0.8));
        double width = size.Width + 2, height = size.Height + 2; // the frame
        place |= width != Width || height != Height;
        (Width, Height) = (width, height);
        if (!place || double.IsNaN(Left) || double.IsNaN(Top)) return;
        Left = Math.Max(area.Left, Math.Min(Left, area.Right - Math.Max(width, MinWidth)));
        Top = Math.Max(area.Top, Math.Min(Top, area.Bottom - Math.Max(height, MinHeight)));
    }

    /// <summary>The pin was let go: it may now be on a smaller display of the same scaling, where its size stays.</summary>
    internal void Dragged() => Resize(place: true);

    private ContextMenu Menu()
    {
        var menu = new ContextMenu { FlowDirection = UiText.Current.FlowDirection };
        void Item(string key, string keys, Action click)
        {
            var item = new MenuItem { Header = UiText.Get(key), InputGestureText = keys };
            item.Click += (_, _) => click();
            menu.Items.Add(item);
        }
        Item("CaptureCopy", "Ctrl+C", Copy);
        Item("CaptureSave", "Ctrl+S", Save);
        menu.Items.Add(new Separator());
        Item("Close", "Esc", Close);
        Item("CapturePinCloseAll", "Shift+Esc", CloseAll);
        return menu;
    }

    private void Copy()
    {
        if (Shown is { } picture) Say(UiText.Get(_to.Copy(picture) ? "CaptureCopied" : "CaptureCopyFailed"));
    }

    private void Save()
    {
        if (Shown is not { } picture) return;
        var failed = _saved is null ? "CaptureSaveFailed" : "CaptureSaveFailedOld";
        try
        {
            _saved = CaptureFile.Save(picture, _to.Folder(), _saved, DateTime.Now);
            Say(UiText.Format("CaptureSaved", Path.GetFileName(_saved)));
        }
        catch (Exception ex) when (CaptureFile.Failed(ex))
        {
            Say(UiText.Get(failed));
        }
    }

    private void Say(string text)
    {
        _said.Visibility = Visibility.Visible;
        _status.Text = "";
        ScreenReader.Announce(_status, text, polite: true);
    }

    /// <summary>The keys of a pin. False leaves the key to Windows.</summary>
    internal bool Command(Key key, ModifierKeys modifiers)
    {
        if (key == Key.Escape && modifiers == ModifierKeys.Shift) CloseAll();
        else if (key == Key.Escape && modifiers == ModifierKeys.None) Close();
        else if (modifiers == ModifierKeys.Control && key == Key.C) Copy();
        else if (modifiers == ModifierKeys.Control && key == Key.S) Save();
        else if (modifiers is ModifierKeys.None or ModifierKeys.Shift && key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            var step = modifiers == ModifierKeys.Shift ? 1 : 8;
            if (key == Key.Left) Left -= step;
            else if (key == Key.Right) Left += step;
            else if (key == Key.Up) Top -= step;
            else Top += step;
        }
        else return false;
        return true;
    }
}
