using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// A dock group opened as a card above its icon: its apps as a grid (a click opens one), a name that can be changed, apps dropped on
/// the card join the group, and each app can be taken out with its menu or the Delete key. Everything works from the keyboard.
/// </summary>
internal sealed class AppGroupCard
{
    private readonly WidgetPopup _popup;
    private readonly Func<AppGroup?> _get;
    private readonly Action<AppGroup> _save;
    private readonly Action<AppGroupApp> _launch;
    private readonly Func<string, string?> _describe;
    private readonly Func<string, ImageSource?> _icon;
    private bool _renaming;

    public FrameworkElement Anchor { get; }

    public AppGroupCard(FrameworkElement anchor, Func<AppGroup?> get, Action<AppGroup> save, Action<AppGroupApp> launch, Func<string, string?> describe, Func<string, ImageSource?> icon)
    {
        Anchor = anchor;
        (_get, _save, _launch, _describe, _icon) = (get, save, launch, describe, icon);
        _popup = new WidgetPopup(anchor);
        _popup.Closed += (_, _) => _renaming = false;
    }

    public bool IsOpen => _popup.IsOpen;
    public void Close() => _popup.Close();

    public void Toggle(bool rename = false)
    {
        if (!_popup.IsOpen) Build(rename);
        _popup.Toggle();
    }

    private void Build(bool rename = false)
    {
        if (_get() is not { } group) return;
        _renaming = rename;
        var root = new StackPanel { AllowDrop = true, Background = Brushes.Transparent, MinWidth = 300 };
        var edit = Ui.IconButton(Ui.Icon("IconEdit", 13), (_, _) => { _renaming = true; Build(); }, UiText.Get("GroupRename"));
        var header = Ui.Header("", () => _popup.Close(), edit);
        header.Children.RemoveAt(header.Children.Count - 1);
        header.Children.Add(_renaming ? RenameBox(group) : Title(group));
        root.Children.Add(header);
        var grid = new WrapPanel { Width = 336, Margin = new Thickness(-2, 4, -2, 0) };
        foreach (var app in group.Members) grid.Children.Add(Tile(group, app));
        grid.Children.Add(AddTile(group));
        root.Children.Add(Ui.FadingScroller(grid, 300));
        if (group.Members.Count == 0)
        {
            var hint = Ui.Text(UiText.Get("GroupEmpty"), 11.5, brushKey: "TextSecondary");
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Margin = new Thickness(2, 6, 2, 0);
            root.Children.Add(hint);
        }
        root.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None; e.Handled = true; };
        root.Drop += (_, e) =>
        {
            e.Handled = true;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) AddPaths(files);
        };
        root.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F2 && !_renaming) { e.Handled = true; _renaming = true; Build(); }
        };
        _popup.SetContent(root, 366);
        if (_renaming) root.Dispatcher.BeginInvoke(() => { if (header.Children.OfType<TextBox>().FirstOrDefault() is { } box) { box.Focus(); box.SelectAll(); } }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private TextBlock Title(AppGroup group)
    {
        var title = Ui.Text(group.Name, 13, FontWeights.SemiBold);
        title.ToolTip = UiText.Get("GroupRenameHint");
        title.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) { _renaming = true; Build(); } };
        return title;
    }

    private TextBox RenameBox(AppGroup group)
    {
        var box = new TextBox { Text = group.Name, MaxLength = ThemeFile.MaxNameLength, MinWidth = 160, Padding = new Thickness(4, 2, 4, 2) };
        box.SetResourceReference(FrameworkElement.StyleProperty, "WidgetTextBox");
        System.Windows.Automation.AutomationProperties.SetName(box, UiText.Get("GroupRename"));
        var done = false;
        void Commit(bool keep)
        {
            if (done) return;
            done = true;
            _renaming = false;
            if (keep && _get() is { } latest) _save(Groups.Rename(latest, box.Text));
            if (_popup.IsOpen) Build();
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Commit(true); }
            else if (e.Key == Key.Escape) { e.Handled = true; Commit(false); }
        };
        box.LostKeyboardFocus += (_, _) => Commit(true);
        return box;
    }

    private FrameworkElement Tile(AppGroup group, AppGroupApp app)
    {
        var icon = new Image { Source = _icon(app.Target), Width = 36, Height = 36, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        var name = Ui.Text(app.Name, 11, FontWeights.SemiBold);
        name.TextAlignment = TextAlignment.Center;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.MaxWidth = 76;
        name.Margin = new Thickness(0, 4, 0, 0);
        var column = new StackPanel { Margin = new Thickness(0, 8, 0, 6) };
        column.Children.Add(icon);
        column.Children.Add(name);
        var button = new Button { Content = column, Width = 82, Margin = new Thickness(2), ToolTip = app.Name, Padding = new Thickness(2, 0, 2, 0), Height = double.NaN };
        button.SetResourceReference(FrameworkElement.StyleProperty, "WidgetTileButton");
        button.Height = double.NaN;
        System.Windows.Automation.AutomationProperties.SetName(button, app.Name);
        button.Click += (_, _) => { _popup.Close(); _launch(app); };
        void Remove() { if (_get() is { } latest) { _save(Groups.Remove(latest, app.Target)); if (_popup.IsOpen) Build(); } }
        button.KeyDown += (_, e) => { if (e.Key == Key.Delete) { e.Handled = true; Remove(); } };
        var menu = new ContextMenu();
        var remove = new MenuItem { Header = UiText.Get("GroupRemoveApp") };
        remove.Click += (_, _) => Remove();
        menu.Items.Add(remove);
        button.ContextMenu = menu;
        return button;
    }

    private FrameworkElement AddTile(AppGroup group)
    {
        var plus = Ui.Icon("IconPlus", 18, brushKey: "TextSecondary");
        plus.HorizontalAlignment = HorizontalAlignment.Center;
        var label = Ui.Text(UiText.Get("GroupAddApp"), 11, brushKey: "TextSecondary");
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.Margin = new Thickness(0, 14, 0, 0);
        var column = new StackPanel { Margin = new Thickness(0, 12, 0, 6) };
        column.Children.Add(plus);
        column.Children.Add(label);
        var button = new Button { Content = column, Width = 82, Margin = new Thickness(2), Height = double.NaN, ToolTip = UiText.Get("GroupAddAppHint") };
        button.SetResourceReference(FrameworkElement.StyleProperty, "WidgetTileButton");
        button.Height = double.NaN;
        System.Windows.Automation.AutomationProperties.SetName(button, UiText.Get("GroupAddApp"));
        button.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = UiText.Get("ShortcutPickFile"), Multiselect = true, DereferenceLinks = false };
            // The dialog is modal: the card is closed meanwhile (it would sit above it) and shown again afterwards.
            _popup.Close();
            if (dialog.ShowDialog() == true) AddPaths(dialog.FileNames);
            Build();
            _popup.Toggle();
        };
        return button;
    }

    private void AddPaths(IEnumerable<string> paths)
    {
        if (_get() is not { } group) return;
        var added = 0;
        foreach (var path in paths)
        {
            if (_describe(path) is not { } target) continue;
            var next = Groups.Add(group, Path.GetFileNameWithoutExtension(path.TrimEnd('\\')) is { Length: > 0 } name ? name : target, target);
            if (next is null) continue;
            group = next;
            added++;
        }
        if (added == 0) { Ui.ShowHud("IconPlus", UiText.Get(group.Members.Count >= Groups.MaxApps ? "GroupFull" : "GroupNothingAdded")); return; }
        _save(group);
        if (_popup.IsOpen) Build();
    }
}

/// <summary>The group's dock icon: a rounded tile holding up to four of its apps' icons.</summary>
internal static class GroupIcon
{
    internal static BitmapSource Render(IReadOnlyList<ImageSource?> icons)
    {
        const int size = 128;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)), new Pen(new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)), 2), new Rect(3, 3, size - 6, size - 6), 26, 26);
            for (var i = 0; i < 4; i++)
            {
                if (i >= icons.Count || icons[i] is not { } icon) continue;
                var cell = new Rect(14 + i % 2 * 52, 14 + i / 2 * 52, 48, 48);
                dc.DrawImage(icon, cell);
            }
            if (icons.Count == 0) dc.DrawText(new FormattedText("+", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 64, Brushes.White, 1.0), new Point(42, 22));
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
