using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the switch of the shortcut sheet, off at first, the key to hold and how long.</summary>
public partial class SettingsWindow
{
    private Func<bool> _shortcutGuideOn = () => PowerToys.ShortcutGuide(); // a test says what PowerToys does

    private void BuildShortcutSheetPanel(StackPanel panel)
    {
        ShortcutSheetSettings Current() => _preferences.Current.ShortcutSheet ?? new();
        void Save(Func<ShortcutSheetSettings, ShortcutSheetSettings> change) =>
            SaveFeature(s => s with { ShortcutSheet = change(s.ShortcutSheet ?? new()).Clean() });

        void Row(string key, Control control)
        {
            AutomationProperties.SetName(control, UiText.Get(key));
            DockPanel.SetDock(control, Dock.Right);
            var label = new TextBlock { Text = UiText.Get(key) };
            label.SetResourceReference(StyleProperty, "SettingsRowLabel");
            var row = new Border { Child = new DockPanel { Children = { control, label } } };
            row.SetResourceReference(StyleProperty, "SettingsRow");
            panel.Children.Add(row);
        }

        TextBlock Help(string key)
        {
            var help = new TextBlock { Text = UiText.Get(key), TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
            help.SetResourceReference(ForegroundProperty, "TextSecondary");
            panel.Children.Add(help);
            return help;
        }

        var on = new CheckBox();
        on.SetResourceReference(StyleProperty, "SettingsSwitch");
        AutomationProperties.SetHelpText(on, UiText.Get("ShortcutSheetHelp"));
        Row("ShortcutSheetSwitch", on);

        string[] keys = [ShortcutSheetSettings.WindowsKey, ShortcutSheetSettings.RightCtrl];
        var key = new ComboBox
        {
            MinWidth = 180, VerticalAlignment = VerticalAlignment.Center,
            ItemsSource = new[] { UiText.Get("ShortcutSheetKeyWin"), UiText.Get("ShortcutSheetKeyRightCtrl") }
        };
        Row("ShortcutSheetKey", key);

        // A time written into the file by hand is offered too, so that it stays chosen.
        int[] times = [.. new[] { 400, 600, 1000, 1500, 2000, Current().Clean().HoldMs }.Distinct().Order()];
        var time = new ComboBox
        {
            MinWidth = 180, VerticalAlignment = VerticalAlignment.Center,
            ItemsSource = times.Select(ms => UiText.Format("ShortcutSheetSeconds", (ms / 1000.0).ToString("0.###", CultureInfo.CurrentCulture))).ToList()
        };
        Row("ShortcutSheetDelay", time);

        Help("ShortcutSheetHelp");
        var guide = Help("ShortcutSheetPowerToys");

        void Show()
        {
            var now = Current().Clean();
            on.IsChecked = now.Enabled;
            key.SelectedIndex = Array.IndexOf(keys, now.Key);
            time.SelectedIndex = Array.IndexOf(times, now.HoldMs);
            guide.Visibility = now.Key == ShortcutSheetSettings.WindowsKey && _shortcutGuideOn() ? Visibility.Visible : Visibility.Collapsed;
        }
        Show();
        // Checked and Unchecked, not Click: a screen reader flips a switch without one.
        on.Checked += (_, _) => Save(s => s with { Enabled = true });
        on.Unchecked += (_, _) => Save(s => s with { Enabled = false });
        key.SelectionChanged += (_, _) =>
        {
            if (key.SelectedIndex < 0) return;
            Save(s => s with { Key = keys[key.SelectedIndex] });
            Show();
        };
        time.SelectionChanged += (_, _) => { if (time.SelectedIndex >= 0) Save(s => s with { HoldMs = times[time.SelectedIndex] }); };
        OnFeatureRefresh(Show);
    }
}
