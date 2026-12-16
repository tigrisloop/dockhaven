using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>
/// "Desktops overview": every Windows virtual desktop as a card with its name, its own wallpaper (when one is set) and the icons of its apps.
/// Click or Enter switches; Left/Right, PageUp/PageDown, the mouse wheel and the number keys move; Esc closes. Not the same as Workspaces.
/// </summary>
public sealed class DesktopsOverviewWindow : OverlayWindow
{
    private static readonly Brush Dim = Ui.Solid("#C80B0C10");
    private readonly IReadOnlyList<VirtualDesktops.Desktop> _desktops;
    private readonly List<Border> _cards = [];
    private readonly int _current;
    private int _selected;

    public static void Toggle(IEnumerable<TrackedWindow> windows)
    {
        if (CloseIfOpen<DesktopsOverviewWindow>()) return;
        var desktops = VirtualDesktops.List();
        if (desktops.Count == 0 || VirtualDesktops.Read() is null)
        {
            Ui.ShowHud("IconLayout", UiText.Get("DesktopsUnavailable"));
            return;
        }
        new DesktopsOverviewWindow(desktops, windows.ToList()).Present();
    }

    private DesktopsOverviewWindow(IReadOnlyList<VirtualDesktops.Desktop> desktops, IReadOnlyList<TrackedWindow> windows) : base(Dim)
    {
        _desktops = desktops;
        _current = Math.Max(0, (VirtualDesktops.Read()?.Current ?? 1) - 1);
        _selected = _current;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var wallpapers = ((App)Application.Current).FeaturePreferences.Current.DesktopWallpapers;
        for (var i = 0; i < desktops.Count; i++)
        {
            var id = desktops[i].Id;
            var apps = windows.Where(w => VirtualDesktops.DesktopOf(w.Handle) == id).ToList();
            row.Children.Add(Card(i, desktops[i], DesktopWallpapers.For(wallpapers, id), apps));
        }
        Root.Children.Add(new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalAlignment = VerticalAlignment.Center });
        PreviewKeyDown += OnKey;
        PreviewMouseWheel += (_, e) => { Move(e.Delta < 0 ? 1 : -1); e.Handled = true; };
        Highlight();
    }

    private Border Card(int index, VirtualDesktops.Desktop desktop, string? wallpaper, IReadOnlyList<TrackedWindow> apps)
    {
        var name = desktop.Name.Length > 0 ? desktop.Name : UiText.Format("DesktopsDefaultName", index + 1);
        var picture = new Border { Width = 300, Height = 170, CornerRadius = new CornerRadius(10), Background = Ui.Solid("#FF1E2230"), ClipToBounds = true };
        if (wallpaper is not null && WallpaperKinds.Of(wallpaper) == WallpaperKind.Image && File.Exists(wallpaper))
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(wallpaper);
                bitmap.DecodePixelWidth = 400;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                bitmap.Freeze();
                picture.Background = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or UnauthorizedAccessException)
            {
                AppLog.Write("Desktops overview wallpaper: " + ex.Message);
            }
        }
        var icons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8) };
        foreach (var app in apps.Where(a => a.ExecutablePath is not null).GroupBy(a => a.ExecutablePath, StringComparer.OrdinalIgnoreCase).Take(8))
        {
            var icon = Ui.FileIcon(app.Key!, 30);
            icon.Margin = new Thickness(3);
            icons.Children.Add(icon);
        }
        picture.Child = icons;
        var title = new TextBlock { Text = name, Foreground = Brushes.White, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 8, 2, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        var count = new TextBlock { Text = UiText.Format("DesktopsAppCount", apps.Count), Foreground = Ui.WhiteSoft, FontSize = 12, Margin = new Thickness(2, 0, 2, 0) };
        var column = new StackPanel();
        column.Children.Add(picture);
        column.Children.Add(title);
        column.Children.Add(count);
        var card = new Border { Child = column, Margin = new Thickness(14), Padding = new Thickness(8), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Cursor = Cursors.Hand, Focusable = true, Background = Ui.Solid("#01000000") };
        System.Windows.Automation.AutomationProperties.SetName(card, name + (index == _current ? ", " + UiText.Get("DesktopsCurrent") : "") + ", " + UiText.Format("DesktopsAppCount", apps.Count));
        card.MouseLeftButtonUp += (_, e) => { _selected = index; Commit(); e.Handled = true; };
        _cards.Add(card);
        return card;
    }

    private void Highlight()
    {
        for (var i = 0; i < _cards.Count; i++)
            _cards[i].BorderBrush = i == _selected ? Ui.Solid("#FF7CCEFF") : i == _current ? Ui.Solid("#55FFFFFF") : Brushes.Transparent;
        if (_selected < _cards.Count) _cards[_selected].BringIntoView();
    }

    private void Move(int by)
    {
        _selected = Math.Clamp(_selected + by, 0, _cards.Count - 1);
        Highlight();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Left or Key.PageUp: Move(FlowDirection == FlowDirection.RightToLeft ? 1 : -1); break;
            case Key.Right or Key.PageDown: Move(FlowDirection == FlowDirection.RightToLeft ? -1 : 1); break;
            case Key.Home: _selected = 0; Highlight(); break;
            case Key.End: _selected = _cards.Count - 1; Highlight(); break;
            case Key.Enter or Key.Space: Commit(); break;
            case >= Key.D1 and <= Key.D9 when e.Key - Key.D1 < _cards.Count: _selected = e.Key - Key.D1; Commit(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Commit()
    {
        var target = _selected;
        var same = target == _current;
        Dismiss();
        if (same) return;
        // Give the focus back first, so the shortcut goes to the shell and not to this closing window.
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!VirtualDesktops.SwitchTo(target)) Ui.ShowHud("IconLayout", UiText.Get("DesktopsUnavailable"));
        };
        timer.Start();
    }

    protected override bool IsBackground(object source) => source is not (Border or TextBlock or Image or System.Windows.Shapes.Path);
}
