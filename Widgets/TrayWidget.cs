using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// The apps running in the background (the icons the hidden taskbar would show by its clock): up to four of their
/// icons in one square. The card lists them all; a click opens the app, a right click opens the app's own menu and
/// the cross closes it (asking first, then ending it if it will not go).
/// </summary>
public sealed class TrayWidget : DockWidget
{
    private enum Closing { Asked, Stubborn }

    private readonly Button _tile;
    private readonly UniformGrid _grid = new() { Rows = 2, Columns = 2 };
    private readonly Path _empty = Ui.Icon("IconApps", 17, brushKey: "TextSecondary");
    private readonly Grid _face = new();
    private readonly WidgetPopup _popup;
    private readonly StackPanel _rows = new();
    private readonly StackPanel _card = new();
    private readonly Dictionary<int, Closing> _closing = [];
    private readonly Dictionary<int, string> _errors = [];
    private readonly DispatcherTimer _refresh = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
    private readonly TextBox _search = new() { MaxLength = 60 };
    private readonly DispatcherTimer _expire = new(DispatcherPriority.Background);
    private bool _started;

    public TrayWidget()
    {
        _face.Children.Add(_grid);
        _face.Children.Add(_empty);
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.VerticalAlignment = VerticalAlignment.Center;
        _tile = Ui.Tile(_face, (_, _) => Toggle(), horizontalPadding: 0);
        _tile.SetResourceReference(FrameworkElement.WidthProperty, "WidgetTileHeight");
        _popup = new WidgetPopup(_tile);
        _popup.Opened += (_, _) => _refresh.Start();
        _popup.Closed += (_, _) => _refresh.Stop();
        _refresh.Tick += (_, _) => Render();

        _card.Children.Add(Ui.Header(UiText.Get("TrayTitle"), () => _popup.Close()));
        _search.SetResourceReference(FrameworkElement.StyleProperty, "WidgetTextBox");
        _search.Margin = new Thickness(0, 0, 0, 8);
        AutomationProperties.SetName(_search, UiText.Get("TraySearch"));
        _search.ToolTip = UiText.Get("TraySearch");
        _search.TextChanged += (_, _) => RenderCard(TrayHost.Shared.Icons);
        _card.Children.Add(_search);
        _expire.Tick += (_, _) => { _expire.Stop(); Render(); };
        _card.Children.Add(Ui.FadingScroller(_rows, 330));
        var hint = Ui.Text(UiText.Get("TrayHint"), 10.5, brushKey: "TextSecondary");
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(2, 10, 2, 0);
        _card.Children.Add(hint);
        _popup.SetContent(_card, 310);
        UiText.Current.PropertyChanged += (_, _) => Render();
    }

    public override string Id => WidgetIds.Tray;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();

    public override void Start()
    {
        if (_started) return;
        _started = true;
        TrayHost.Shared.Changed += HostChanged;
        Render();
    }

    public override void Stop()
    {
        _started = false;
        TrayHost.Shared.Changed -= HostChanged;
        _expire.Stop();
        _refresh.Stop();
        _popup.Close();
    }

    private void HostChanged(object? sender, EventArgs e) => Render();

    private void Toggle()
    {
        Render();
        _popup.Toggle();
    }

    private static App? HostApp => Application.Current as App;

    private static TrayRule RuleOf(TrayIcon icon) => HostApp is { } app
        ? TrayRules.RuleFor(app.Prefs.TrayRules, app.Prefs.TrayDefaultRule, TrayRules.KeyOf(icon.Guid, icon.Path)) : TrayRule.Show;

    private static bool IsShown(TrayIcon icon) => TrayRules.Shown(RuleOf(icon), icon.LastChangeUtc, DateTime.UtcNow);

    private void Render()
    {
        if (!_started) return; // a hidden widget does no work (and arms no timer) when the language changes
        var icons = TrayHost.Shared.Icons;
        RenderTile(icons.Where(IsShown).ToList(), icons.Count);
        RenderCard(icons);
        // An "only when it changes" icon leaves the tile by itself: one timer, set only while such an icon is on the tile.
        var left = icons.Where(i => RuleOf(i) == TrayRule.OnChange && IsShown(i)).Select(i => TrayRules.ChangeWindow - (DateTime.UtcNow - i.LastChangeUtc)).DefaultIfEmpty(TimeSpan.Zero).Min();
        _expire.Stop();
        if (left > TimeSpan.Zero) { _expire.Interval = left + TimeSpan.FromMilliseconds(250); _expire.Start(); }
    }

    private void RenderTile(IReadOnlyList<TrayIcon> icons, int total)
    {
        _grid.Children.Clear();
        _empty.Visibility = icons.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var cell = Math.Max(14, ((Application.Current.TryFindResource("WidgetTileHeight") as double? ?? 40) - 12) / 2);
        var shown = icons.Count > 4 ? 3 : icons.Count;
        for (var i = 0; i < shown; i++)
        {
            var image = new Image { Source = icons[i].Image, Width = cell - 3, Height = cell - 3, Stretch = Stretch.Uniform, Margin = new Thickness(1.5) };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            _grid.Children.Add(image);
        }
        if (icons.Count > 4)
        {
            var more = Ui.Text("+" + (icons.Count - 3), 9.5, FontWeights.Bold, brushKey: "TextSecondary");
            more.HorizontalAlignment = HorizontalAlignment.Center;
            more.VerticalAlignment = VerticalAlignment.Center;
            _grid.Children.Add(more);
        }
        _tile.ToolTip = total == 0 ? UiText.Get("TrayEmpty") : UiText.Format("TrayCount", total);
    }

    private void RenderCard(IReadOnlyList<TrayIcon> icons)
    {
        _rows.Children.Clear();
        foreach (var pid in _closing.Keys.Where(pid => icons.All(i => i.ProcessId != pid)).ToList()) _closing.Remove(pid);
        if (icons.Count == 0)
        {
            var none = Ui.Text(UiText.Get("TrayEmpty"), 11.5, brushKey: "TextSecondary");
            none.TextWrapping = TextWrapping.Wrap;
            none.Margin = new Thickness(2, 4, 2, 4);
            _rows.Children.Add(none);
            return;
        }
        var matching = icons.Where(icon => TrayRules.Matches(_search.Text, icon.Title, icon.Tip, icon.Name)).ToList();
        if (matching.Count == 0)
        {
            var none = Ui.Text(UiText.Get("TrayNoMatch"), 11.5, brushKey: "TextSecondary");
            none.Margin = new Thickness(2, 4, 2, 4);
            _rows.Children.Add(none);
            return;
        }
        foreach (var icon in matching.Where(IsShown)) _rows.Children.Add(Row(icon));
        var more = matching.Where(icon => !IsShown(icon)).ToList();
        if (more.Count == 0) return;
        var caption = Ui.Text(UiText.Format("TrayMore", more.Count), 10.5, FontWeights.SemiBold, brushKey: "TextSecondary");
        caption.Margin = new Thickness(2, 10, 2, 4);
        _rows.Children.Add(caption);
        foreach (var icon in more) _rows.Children.Add(Row(icon));
    }

    private static string RuleName(TrayRule rule) => UiText.Get("TrayRule" + rule);

    /// <summary>The small button on a row: shows the icon's rule and goes to the next one when pressed.</summary>
    private FrameworkElement RuleButton(TrayIcon icon)
    {
        var rule = RuleOf(icon);
        var glyph = rule switch { TrayRule.Show => "IconPin", TrayRule.Overflow => "IconEyeOff", _ => "IconBell" };
        var button = Ui.IconButton(Ui.Icon(glyph, 11, brushKey: "TextSecondary"),
            (_, _) => SetRule(icon, TrayRules.Next(rule)), UiText.Format("TrayRuleButton", RuleName(rule)));
        AutomationProperties.SetName(button, UiText.Format("TrayRuleButton", RuleName(rule)));
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Margin = new Thickness(6, 0, 0, 0);
        return button;
    }

    private void SetRule(TrayIcon icon, TrayRule rule)
    {
        if (HostApp is not { } app || TrayRules.KeyOf(icon.Guid, icon.Path) is not { } key) return;
        app.Change(() =>
        {
            if (app.Prefs.TrayRules.Count >= TrayRules.MaxRules && !app.Prefs.TrayRules.ContainsKey(key)) return;
            app.Prefs.TrayRules[key] = rule;
        });
        Render();
    }

    private FrameworkElement Row(TrayIcon icon)
    {
        var row = new DockPanel { LastChildFill = true };
        var image = new Image { Source = icon.Image, Width = 20, Height = 20, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        DockPanel.SetDock(image, Dock.Left);
        row.Children.Add(image);

        if (TrayRules.KeyOf(icon.Guid, icon.Path) is not null)
        {
            var ruleButton = RuleButton(icon);
            DockPanel.SetDock(ruleButton, Dock.Right);
            row.Children.Add(ruleButton);
        }

        if (icon.CanClose)
        {
            FrameworkElement action;
            if (_closing.TryGetValue(icon.ProcessId, out var state) && state == Closing.Stubborn)
            {
                var force = Ui.Pill(UiText.Get("TrayForceClose"), (_, _) => Force(icon));
                force.Height = 24;
                force.Padding = new Thickness(9, 2, 9, 2);
                force.Foreground = Ui.Solid("#FFFF6B5E");
                action = force;
            }
            else
            {
                action = Ui.IconButton(Ui.Icon("IconClose", 10, brushKey: "TextSecondary"), (_, _) => Close(icon), UiText.Get("TrayClose"));
                action.IsEnabled = !_closing.ContainsKey(icon.ProcessId);
            }
            action.VerticalAlignment = VerticalAlignment.Center;
            action.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(action, Dock.Right);
            row.Children.Add(action);
        }

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = Ui.Text(icon.Title, 12.5, FontWeights.SemiBold);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        words.Children.Add(title);
        var detail = _errors.TryGetValue(icon.ProcessId, out var error) ? error
            : _closing.TryGetValue(icon.ProcessId, out var closing) ? UiText.Get(closing == Closing.Asked ? "TrayClosing" : "TrayStillRunning")
            : icon.Detail;
        if (detail.Length > 0)
        {
            var line = Ui.Text(detail, 10.5, brushKey: "TextSecondary");
            line.TextTrimming = TextTrimming.CharacterEllipsis;
            words.Children.Add(line);
        }
        row.Children.Add(words);

        var surface = new Border { Child = row, CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 6, 6, 6), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        surface.ToolTip = icon.Tip.Length > 0 ? icon.Tip : null;
        surface.MouseEnter += (_, _) => surface.SetResourceReference(Border.BackgroundProperty, "SurfaceHover");
        surface.MouseLeave += (_, _) => surface.Background = Brushes.Transparent;
        surface.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && IsInButton(source, surface)) return;
            e.Handled = true;
            _popup.Close();
            if (e.ClickCount >= 2) TrayHost.DoubleClick(icon);
            else TrayHost.Click(icon);
        };
        surface.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            _popup.Close();
            // The app's own menu opens at the pointer once the card is out of the way.
            Dispatcher.CurrentDispatcher.BeginInvoke(() => TrayHost.RightClick(icon), DispatcherPriority.Background);
        };
        return surface;
    }

    private static bool IsInButton(DependencyObject source, DependencyObject stop)
    {
        for (var node = source; node is not null && !ReferenceEquals(node, stop); node = VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node))
            if (node is ButtonBase) return true;
        return false;
    }

    /// <summary>Asks the app to close; if it is still running a moment later, offers to end it.</summary>
    private void Close(TrayIcon icon)
    {
        _errors.Remove(icon.ProcessId);
        if (!TrayHost.AskToClose(icon)) return;
        var pid = icon.ProcessId;
        _closing[pid] = Closing.Asked;
        Render();
        var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            if (TrayHost.IsRunningProcess(pid) && icon.IsAlive) _closing[pid] = Closing.Stubborn;
            else _closing.Remove(pid);
            Render();
        };
        wait.Start();
    }

    private void Force(TrayIcon icon)
    {
        var error = TrayHost.ForceClose(icon);
        _closing.Remove(icon.ProcessId);
        if (error is not null) _errors[icon.ProcessId] = error;
        else
        {
            _errors.Remove(icon.ProcessId);
            Ui.ShowHud("IconCheck", UiText.Format("TrayClosed", icon.Title));
        }
        // Its icon leaves the list once its window is gone.
        var later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        later.Tick += (_, _) => { later.Stop(); Render(); };
        later.Start();
        Render();
    }
}
