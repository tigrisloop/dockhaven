using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the low battery alert, and the label and list row that more places build from.</summary>
public partial class SettingsWindow
{
    private bool _fillingPanels;
    private static readonly int[] LowBatteryLevels = [0, 10, 15, 20, 30];

    private void ShowLowBattery()
    {
        _fillingPanels = true;
        LowBatteryBox.Items.Clear();
        foreach (var level in LowBatteryLevels) LowBatteryBox.Items.Add(level == 0 ? UiText.Get("LowBatteryOff") : level + "%");
        LowBatteryBox.SelectedIndex = Math.Max(0, Array.IndexOf(LowBatteryLevels, _preferences.Current.LowBatteryAlert));
        LowBatteryBox.SelectionChanged -= LowBatteryChanged;
        LowBatteryBox.SelectionChanged += LowBatteryChanged;
        _fillingPanels = false;
    }

    private void LowBatteryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingPanels || LowBatteryBox.SelectedIndex < 0) return;
        _preferences.Save(_preferences.Current with { LowBatteryAlert = LowBatteryLevels[LowBatteryBox.SelectedIndex] });
    }

    private static (FrameworkElement Row, ComboBox Box) Combo(string label, IReadOnlyList<string> items, int selected)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var text = new TextBlock { Text = label, Width = 150, VerticalAlignment = VerticalAlignment.Center };
        var box = new ComboBox { MinWidth = 180, ItemsSource = items, SelectedIndex = selected };
        AutomationProperties.SetName(box, label);
        row.Children.Add(text);
        row.Children.Add(box);
        return (row, box);
    }
}
