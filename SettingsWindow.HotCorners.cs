using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings, Hot corners: a switch, the hold time, one action per corner and a switch per display.</summary>
public partial class SettingsWindow
{
    private bool _fillingHotCorners;
    private static readonly int[] LowBatteryLevels = [0, 10, 15, 20, 30];

    private void ShowLowBattery()
    {
        _fillingHotCorners = true;
        LowBatteryBox.Items.Clear();
        foreach (var level in LowBatteryLevels) LowBatteryBox.Items.Add(level == 0 ? UiText.Get("LowBatteryOff") : level + "%");
        LowBatteryBox.SelectedIndex = Math.Max(0, Array.IndexOf(LowBatteryLevels, _preferences.Current.LowBatteryAlert));
        LowBatteryBox.SelectionChanged -= LowBatteryChanged;
        LowBatteryBox.SelectionChanged += LowBatteryChanged;
        _fillingHotCorners = false;
    }

    private void LowBatteryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingHotCorners || LowBatteryBox.SelectedIndex < 0) return;
        _preferences.Save(_preferences.Current with { LowBatteryAlert = LowBatteryLevels[LowBatteryBox.SelectedIndex] });
    }

    private HotCornerSettings HotCornerNow => _preferences.Current.HotCorners ?? new HotCornerSettings();

    private void SaveHotCorners(HotCornerSettings value)
    {
        if (_fillingHotCorners) return;
        _preferences.Save(_preferences.Current with { HotCorners = value.Clean() });
    }

    private void ShowHotCorners()
    {
        _fillingHotCorners = true;
        HotCornerPanel.Children.Clear();
        var now = HotCornerNow.Clean();
        var on = new CheckBox { Content = UiText.Get("HotCornersOn"), IsChecked = now.Enabled, Margin = new Thickness(0, 8, 0, 4) };
        AutomationProperties.SetName(on, UiText.Get("HotCornersOn"));
        on.Click += (_, _) => SaveHotCorners(HotCornerNow with { Enabled = on.IsChecked == true });
        HotCornerPanel.Children.Add(on);

        var delay = Combo(UiText.Get("HotCornersDelay"), HotCornerSettings.Delays.Select(ms => ms + " ms").ToList(), Math.Max(0, Array.IndexOf(HotCornerSettings.Delays, now.DelayMs)));
        delay.Box.SelectionChanged += (_, _) => { if (delay.Box.SelectedIndex >= 0) SaveHotCorners(HotCornerNow with { DelayMs = HotCornerSettings.Delays[delay.Box.SelectedIndex] }); };
        HotCornerPanel.Children.Add(delay.Row);

        var names = HotCornerSettings.Actions.Select(action => UiText.Get("HotAction_" + action)).ToList();
        void AddCorner(string key, string current, Func<HotCornerSettings, string, HotCornerSettings> set)
        {
            var corner = Combo(UiText.Get(key), names, Math.Max(0, Array.IndexOf(HotCornerSettings.Actions, current)));
            corner.Box.SelectionChanged += (_, _) => { if (corner.Box.SelectedIndex >= 0) SaveHotCorners(set(HotCornerNow, HotCornerSettings.Actions[corner.Box.SelectedIndex])); };
            HotCornerPanel.Children.Add(corner.Row);
        }
        AddCorner("HotCornerTopLeft", now.TopLeft, (s, a) => s with { TopLeft = a });
        AddCorner("HotCornerTopRight", now.TopRight, (s, a) => s with { TopRight = a });
        AddCorner("HotCornerBottomLeft", now.BottomLeft, (s, a) => s with { BottomLeft = a });
        AddCorner("HotCornerBottomRight", now.BottomRight, (s, a) => s with { BottomRight = a });

        foreach (var display in Displays.Read().Where(d => d.Key.Length > 0))
        {
            var label = UiText.Format("HotCornersDisplay", display.Id);
            var box = new CheckBox { Content = label, IsChecked = now.OffDisplays?.Contains(display.Key) != true, Margin = new Thickness(0, 4, 0, 0) };
            AutomationProperties.SetName(box, label);
            var key = display.Key;
            box.Click += (_, _) =>
            {
                var off = (HotCornerNow.OffDisplays ?? []).Where(k => k != key).ToList();
                if (box.IsChecked != true) off.Add(key);
                SaveHotCorners(HotCornerNow with { OffDisplays = off });
            };
            HotCornerPanel.Children.Add(box);
        }
        _fillingHotCorners = false;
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
