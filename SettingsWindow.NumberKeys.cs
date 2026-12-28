using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the switch of the number keys for dock items, off at first.</summary>
public partial class SettingsWindow
{
    private void BuildNumberKeysPanel(StackPanel panel)
    {
        var on = new CheckBox();
        on.SetResourceReference(StyleProperty, "SettingsSwitch");
        AutomationProperties.SetName(on, UiText.Get("NumberKeysSwitch"));
        AutomationProperties.SetHelpText(on, UiText.Get("NumberKeysHelp"));
        DockPanel.SetDock(on, Dock.Right);
        var label = new TextBlock { Text = UiText.Get("NumberKeysSwitch") };
        label.SetResourceReference(StyleProperty, "SettingsRowLabel");
        var row = new Border { Child = new DockPanel { Children = { on, label } } };
        row.SetResourceReference(StyleProperty, "SettingsRow");
        panel.Children.Add(row);

        var help = new TextBlock { Text = UiText.Get("NumberKeysHelp"), TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
        help.SetResourceReference(ForegroundProperty, "TextSecondary");
        panel.Children.Add(help);

        void Show() => on.IsChecked = _preferences.Current.NumberKeys?.Enabled == true;
        Show();
        void Save(bool enabled) => SaveFeature(s => s with { NumberKeys = (s.NumberKeys ?? new()) with { Enabled = enabled } });
        // Checked and Unchecked, not Click: a screen reader flips a switch without one.
        on.Checked += (_, _) => Save(true);
        on.Unchecked += (_, _) => Save(false);
        OnFeatureRefresh(Show);
    }
}
