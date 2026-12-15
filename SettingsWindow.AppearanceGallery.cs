using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;
using static Dockhaven.DesktopWidgets.Desk;

namespace Dockhaven;

public partial class SettingsWindow
{
    private void AppearanceGallery_Click(object sender, RoutedEventArgs e)
    {
        var title = L("Tema galerisi", "Appearance gallery", "معرض المظهر");
        var dialog = MainWindow.LayoutDialog(title, out var body, this);
        var picker = new ListBox { Height = 148, SelectedValuePath = "Tag" };
        AutomationProperties.SetName(picker, title);
        foreach (var look in ThemeStyles.Available)
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal };
            item.Children.Add(MiniDock(look));
            item.Children.Add(new TextBlock { Text = look.Name });
            var row = new ListBoxItem { Tag = look.Id, Content = item };
            AutomationProperties.SetName(row, look.Name);
            picker.Items.Add(row);
        }
        body.Children.Add(picker);
        var preview = new DockPreview { Margin = new Thickness(0, 8, 0, 8) };
        body.Children.Add(preview);
        var samples = new WrapPanel();
        foreach (var (label, surface) in new[]
        {
            (UiText.Get("WidgetPlacementTop"), "DockMaterial"),
            (UiText.Get("MenuWidgets"), "WidgetTileFill"),
            (UiText.Get("QuickSearchHint"), "WidgetPopupFill")
        })
        {
            var sample = new Border { CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 8, 4), Padding = new Thickness(10, 6, 10, 6) };
            sample.SetResourceReference(BackgroundProperty, surface);
            var text = new TextBlock { Text = label };
            text.SetResourceReference(ForegroundProperty, "TextPrimary");
            sample.Child = text;
            samples.Children.Add(sample);
        }
        body.Children.Add(samples);
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedValue is not string candidate) return;
            var settings = _preferences.Current with { Style = candidate };
            var overlays = samples.Resources.MergedDictionaries;
            overlays.Clear();
            if (ThemeStyles.Overlay(ThemeStyles.Find(candidate)) is { } palette) overlays.Add(palette);
            preview.Show(settings, settings.WidgetOptions.VisibleWidgets.Count());
        };
        picker.SelectedValue = SelectedStyle();
        MainWindow.AddDialogActions(dialog, body, UiText.Get("Apply"), () =>
        {
            var choices = StylePicker.Children.OfType<RadioButton>();
            if (choices.FirstOrDefault(choice => Equals(choice.Tag, picker.SelectedValue)) is not { } selected) return false;
            selected.IsChecked = true;
            return true;
        });
        dialog.Loaded += (_, _) => picker.Focus();
        dialog.ShowDialog();
    }
}
