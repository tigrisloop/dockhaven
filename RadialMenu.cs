using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>
/// A round menu around the pointer with up to 8 items. Move toward an item and click (or press its number); Esc or a click outside closes it.
/// Opens from the hotkey Alt+Shift+R or from a hot corner. Items: built-in actions, workspaces, programs (see <see cref="RadialMenuModel"/>).
/// </summary>
public sealed class RadialMenuWindow : OverlayWindow
{
    private const double Radius = 120, Inner = 34, Reach = 190;
    private static readonly Brush Dim = Ui.Solid("#8C0B0C10");
    private readonly List<(string Token, string Title)> _items;
    private readonly List<Border> _tiles = [];
    private readonly Canvas _canvas = new();
    private readonly TextBlock _label = new() { Foreground = Brushes.White, FontSize = 14, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, Width = 220 };
    private Point _center;
    private int _hot = -1;

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }

    public static void Toggle()
    {
        if (CloseIfOpen<RadialMenuWindow>()) return;
        var app = (App)Application.Current;
        var settings = app.FeaturePreferences.Current;
        var items = RadialMenuModel.Clean(settings.RadialItems)
            .Select(token => (token, Title: TitleOf(token, settings)))
            .Where(i => i.Title is not null).Select(i => (i.token, i.Title!)).ToList();
        if (items.Count == 0) { Ui.ShowHud("IconApps", UiText.Get("RadialEmpty")); return; }
        new RadialMenuWindow(items).Present();
    }

    private static string? TitleOf(string token, DockSettings settings)
    {
        var value = token[(token.IndexOf(':') + 1)..];
        return token.Split(':')[0] switch
        {
            "action" => UiText.Get("HotAction_" + value),
            "workspace" => Workspaces.Find(settings.Workspaces, value)?.Name,
            "app" => System.IO.Path.GetFileNameWithoutExtension(value),
            _ => null
        };
    }

    private RadialMenuWindow(List<(string Token, string Title)> items) : base(Dim)
    {
        _items = items;
        Root.Children.Add(_canvas);
        KeyDown += OnKey;
        MouseMove += (_, e) => Hover(e.GetPosition(_canvas));
        MouseLeftButtonUp += (_, e) => { if (_hot >= 0) { Run(_hot); e.Handled = true; } };
    }

    protected override bool IsBackground(object source) => ReferenceEquals(source, _canvas) || (source is Border b && !_tiles.Contains(b) && !ReferenceEquals(b, Root));

    protected override void OnShown()
    {
        // Cover the display the pointer is on (pixels), whatever its scale; then lay the ring out around the pointer in that window's own units.
        GetCursorPos(out var cursor);
        var display = Displays.FromPoint(new Point(cursor.X, cursor.Y));
        if (!Displays.TryGetAreas(display.Handle, out var bounds, out _)) return;
        if (PresentationSource.FromVisual(this) is not HwndSource source) return;
        Displays.Move(source.Handle, bounds);
        var scale = source.CompositionTarget?.TransformToDevice.M11 ?? 1;
        var (x, y) = RadialMenuModel.KeepOnScreen((cursor.X - bounds.X) / scale, (cursor.Y - bounds.Y) / scale, Reach,
            0, 0, bounds.Width / scale, bounds.Height / scale);
        _center = new Point(x, y);
        Width = bounds.Width / scale;
        Height = bounds.Height / scale;
        Build();
        Focus();
    }

    private void Build()
    {
        for (var i = 0; i < _items.Count; i++)
        {
            var (dx, dy) = RadialMenuModel.ItemCenter(i, _items.Count, Radius);
            var tile = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(32), Background = Ui.Solid("#E61E2230"), BorderThickness = new Thickness(2), BorderBrush = Ui.Solid("#44FFFFFF") };
            var number = new TextBlock { Text = (i + 1).ToString(), Foreground = Ui.WhiteSoft, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 10, 0) };
            var content = new Grid();
            content.Children.Add(IconOf(_items[i].Token));
            content.Children.Add(number);
            tile.Child = content;
            System.Windows.Automation.AutomationProperties.SetName(tile, (i + 1) + ": " + _items[i].Title);
            Canvas.SetLeft(tile, _center.X + dx - 32);
            Canvas.SetTop(tile, _center.Y + dy - 32);
            _tiles.Add(tile);
            _canvas.Children.Add(tile);
        }
        Canvas.SetLeft(_label, _center.X - 110);
        Canvas.SetTop(_label, _center.Y - 12);
        _canvas.Children.Add(_label);
    }

    private static UIElement IconOf(string token)
    {
        var value = token[(token.IndexOf(':') + 1)..];
        if (token.StartsWith("app:", StringComparison.Ordinal)) return Ui.FileIcon(value, 30);
        var icon = Ui.Icon(token.StartsWith("workspace:", StringComparison.Ordinal) ? "IconApps" : value switch
        {
            "quicksearch" => "IconSearch", "lock" => "IconLock", "desktops" or "overview" => "IconLayout", _ => "IconApps"
        }, 24, Ui.White, null);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        return icon;
    }

    private void Hover(Point at)
    {
        var index = RadialMenuModel.IndexAt(at.X - _center.X, at.Y - _center.Y, _items.Count, Inner);
        if (index == _hot) return;
        _hot = index;
        for (var i = 0; i < _tiles.Count; i++) _tiles[i].BorderBrush = i == _hot ? Ui.Solid("#FF7CCEFF") : Ui.Solid("#44FFFFFF");
        _label.Text = _hot >= 0 ? _items[_hot].Title : "";
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var number = e.Key is >= Key.D1 and <= Key.D8 ? e.Key - Key.D1 : e.Key is >= Key.NumPad1 and <= Key.NumPad8 ? e.Key - Key.NumPad1 : -1;
        if (number < 0 || number >= _items.Count) return;
        e.Handled = true;
        Run(number);
    }

    private void Run(int index)
    {
        var token = _items[index].Token;
        Dismiss();
        var app = (App)Application.Current;
        var value = token[(token.IndexOf(':') + 1)..];
        try
        {
            switch (token.Split(':')[0])
            {
                case "action": HotCornerHost.RunAction(value); break;
                case "workspace": app.RunWorkspace(value, openAgain: false); break;
                case "app":
                    if (!ShortcutPolicy.Allowed(value)) { AppLog.Write("Radial menu refused a program"); return; }
                    app.FeatureDock?.OpenPinnedByPath(value);
                    break;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or COMException)
        {
            AppLog.Write("Radial menu " + token.Split(':')[0] + ": " + ex.Message);
        }
    }
}
