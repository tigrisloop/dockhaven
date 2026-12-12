using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Dockhaven.Models;
using Dockhaven.Services;
using static Dockhaven.DesktopWidgets.Desk;

namespace Dockhaven;

public partial class MainWindow
{
    private void EditDockLayout()
    {
        if (_widgetBar.IsEditing) _widgetBar.SetEditing(false);
        var title = L("Dock düzeni", "Dock layout", "تخطيط الشريط");
        var dialog = LayoutDialog(title, out var body);
        var current = _preferences.Current.WidgetOptions;
        var pins = _pinnedApps.ToList();
        var movable = current.EffectiveOrder.Where(id => !WidgetIds.Corner.Contains(id)).ToList();
        var apps = OrderList(pins, app => app.Name, L("Sabitlenenler", "Pinned items", "العناصر المثبتة"));
        var widgets = OrderList(movable, id => UiText.Get("Widget_" + id), UiText.Get("MenuWidgets"));
        var column = new UniformGrid { Columns = 2 };
        column.Children.Add(apps);
        column.Children.Add(widgets);
        body.Children.Add(column);
        AddDialogActions(dialog, body, UiText.Get("MenuEditDone"), () =>
        {
            // The modal dialog leaves background updates running. Keep pins added by another entry point.
            var ordered = pins.Where(_pinnedApps.Contains).Concat(_pinnedApps.Except(pins)).ToList();
            var latest = _preferences.Current;
            var updated = latest with
            {
                PinOrder = ordered.Select(app => app.ExecutablePath).ToArray(),
                Widgets = latest.WidgetOptions with { Order = movable }
            };
            if (_preferences.Save(updated) is { } error)
            {
                MessageBox.Show(dialog, error, title);
                return false;
            }
            for (var index = 0; index < ordered.Count; index++)
                _pinnedApps.Move(_pinnedApps.IndexOf(ordered[index]), index);
            return true;
        });
        dialog.ShowDialog();
    }

    private static StackPanel OrderList<T>(List<T> items, Func<T, string> label, string title)
    {
        var column = new StackPanel { Margin = new Thickness(4) };
        var list = new ListBox { Height = 240, AllowDrop = true };
        AutomationProperties.SetName(list, title);
        column.Children.Add(new TextBlock { Text = title, Margin = new Thickness(0, 0, 0, 6) });
        column.Children.Add(list);
        var dragStart = new Point();
        ListBoxItem? dragged = null;
        list.PreviewMouseLeftButtonDown += (_, e) =>
        {
            dragStart = e.GetPosition(list);
            dragged = ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) as ListBoxItem;
        };
        list.PreviewMouseMove += (_, e) =>
        {
            var distance = e.GetPosition(list) - dragStart;
            if (e.LeftButton != MouseButtonState.Pressed || dragged is null ||
                Math.Abs(distance.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(distance.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var row = dragged;
            dragged = null;
            DragDrop.DoDragDrop(row, new DataObject(title, list.Items.IndexOf(row)), DragDropEffects.Move);
        };
        list.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(title) ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        list.Drop += (_, e) =>
        {
            if (e.Data.GetData(title) is int from &&
                ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) is ListBoxItem target)
                Move(from, list.Items.IndexOf(target));
        };
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (offset, name) in new[]
        {
            (-1, L("Yukarı", "Move up", "نقل لأعلى")),
            (1, L("Aşağı", "Move down", "نقل لأسفل"))
        })
        {
            var button = new Button { Content = name, Margin = new Thickness(0, 6, 6, 0) };
            button.Click += (_, _) => Move(list.SelectedIndex, list.SelectedIndex + offset);
            controls.Children.Add(button);
        }
        column.Children.Add(controls);
        Refresh();
        list.SelectedIndex = items.Count == 0 ? -1 : 0;
        return column;

        void Refresh()
        {
            list.Items.Clear();
            foreach (var item in items) list.Items.Add(new ListBoxItem { Content = label(item) });
        }

        void Move(int from, int to)
        {
            if (from < 0 || from >= items.Count || to < 0 || to >= items.Count || from == to) return;
            var item = items[from];
            items.RemoveAt(from);
            items.Insert(to, item);
            var row = list.Items[from];
            list.Items.RemoveAt(from);
            list.Items.Insert(to, row);
            list.SelectedIndex = to;
            list.ScrollIntoView(row);
        }
    }

    private void ShowWidgetPicker()
    {
        var options = _preferences.Current.WidgetOptions;
        var hidden = options.EffectiveOrder.Where(id => !options.IsVisible(id)).ToArray();
        var dialog = LayoutDialog(L("Widget ekle", "Add widgets", "إضافة أدوات"), out var body);
        var search = new TextBox { Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetName(search, L("Widget ara", "Search widgets", "البحث في الأدوات"));
        body.Children.Add(search);
        var list = new ListBox { Height = 184, DisplayMemberPath = "Name", SelectedValuePath = "Id" };
        AutomationProperties.SetName(list, UiText.Get("MenuWidgets"));
        body.Children.Add(list);
        var placements = new[] { WidgetPlacement.TopBar, WidgetPlacement.DockLeft, WidgetPlacement.DockRight };
        var placement = new ComboBox
        {
            ItemsSource = new[] { UiText.Get("WidgetPlacementTop"), UiText.Get("WidgetPlacementDockLeft"), UiText.Get("WidgetPlacementDockRight") },
            SelectedIndex = Array.IndexOf(placements, _preferences.Current.WidgetPlacement), Margin = new Thickness(0, 8, 0, 0)
        };
        AutomationProperties.SetName(placement, UiText.Get("WidgetPlacement"));
        body.Children.Add(placement);
        var preview = new DockPreview { Margin = new Thickness(0, 8, 0, 0) };
        body.Children.Add(preview);
        search.TextChanged += (_, _) => Filter();
        placement.SelectionChanged += (_, _) => Preview();
        list.SelectionChanged += (_, _) => Preview();
        dialog.Loaded += (_, _) => search.Focus();
        AddDialogActions(dialog, body, L("Ekle", "Add widget", "إضافة الأداة"), () =>
        {
            if (list.SelectedValue is not string id || placement.SelectedIndex < 0) return false;
            var latest = _preferences.Current;
            var widgets = latest.WidgetOptions;
            var updated = latest with
            {
                Widgets = widgets with { Hidden = (widgets.Hidden ?? []).Where(h => h != id).ToArray() },
                WidgetPlacement = placements[placement.SelectedIndex]
            };
            if (_preferences.Save(updated) is not { } error) return true;
            MessageBox.Show(dialog, error, dialog.Title);
            return false;
        });
        if (hidden.Length == 0) body.Children.Insert(0, new TextBlock { Text = UiText.Get("EditAllShown") });
        Filter();
        dialog.ShowDialog();

        void Filter()
        {
            var selected = list.SelectedValue;
            list.ItemsSource = hidden.Select(id => new { Id = id, Name = UiText.Get("Widget_" + id) })
                .Where(item => item.Name.Contains(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase))
                .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            list.SelectedValue = selected;
            if (list.SelectedIndex < 0 && list.Items.Count > 0) list.SelectedIndex = 0;
            Preview();
        }

        void Preview()
        {
            if (placement.SelectedIndex < 0) return;
            preview.Show(_preferences.Current with { WidgetPlacement = placements[placement.SelectedIndex] },
                options.VisibleWidgets.Count() + (list.SelectedIndex >= 0 ? 1 : 0));
        }
    }

    internal static Window LayoutDialog(string title, out StackPanel body, Window? owner = null)
    {
        body = new StackPanel { Margin = new Thickness(18) };
        var dialog = new Window
        {
            Title = title, Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            Width = 580, MinWidth = 360, SizeToContent = SizeToContent.Height,
            MaxHeight = SystemParameters.WorkArea.Height, Owner = owner,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Language = UiText.ContentLanguage, FlowDirection = UiText.Current.Language == AppLanguage.Arabic
                ? FlowDirection.RightToLeft : FlowDirection.LeftToRight
        };
        dialog.SetResourceReference(BackgroundProperty, "SettingsBackground");
        dialog.SetResourceReference(ForegroundProperty, "TextPrimary");
        dialog.SetResourceReference(FontFamilyProperty, "InterfaceFont");
        return dialog;
    }

    internal static void AddDialogActions(Window dialog, Panel body, string applyLabel, Func<bool> apply)
    {
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Content = applyLabel, Padding = new Thickness(12, 5, 12, 5) };
        ok.Click += (_, _) => { if (apply()) dialog.DialogResult = true; };
        actions.Children.Add(ok);
        actions.Children.Add(new Button { Content = L("Vazgeç", "Cancel", "إلغاء"), IsCancel = true, Margin = new Thickness(8, 0, 0, 0), Padding = ok.Padding });
        body.Children.Add(actions);
    }
}
