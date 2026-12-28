using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the switch of "Put windows back after a display change", off at first.</summary>
public partial class SettingsWindow
{
    private void BuildDisplayRestorePanel(StackPanel panel)
    {
        var on = new CheckBox();
        on.SetResourceReference(StyleProperty, "SettingsSwitch");
        AutomationProperties.SetName(on, UiText.Get("DisplayRestore_Switch"));
        AutomationProperties.SetHelpText(on, UiText.Get("DisplayRestore_Help"));
        DockPanel.SetDock(on, Dock.Right);
        var label = new TextBlock { Text = UiText.Get("DisplayRestore_Switch"), TextWrapping = TextWrapping.Wrap };
        label.SetResourceReference(StyleProperty, "SettingsRowLabel");
        var row = new Border { Child = new DockPanel { Children = { on, label } } };
        row.SetResourceReference(StyleProperty, "SettingsRow");
        panel.Children.Add(row);

        var help = new TextBlock { Text = UiText.Get("DisplayRestore_Help"), TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
        help.SetResourceReference(ForegroundProperty, "TextSecondary");
        panel.Children.Add(help);

        void Show() => on.IsChecked = _preferences.Current.DisplayRestore?.Enabled == true;
        Show();
        // Not Click: Narrator's toggle does not raise it.
        void Save(bool enabled) => SaveFeature(s => s with { DisplayRestore = ((s.DisplayRestore ?? new()) with { Enabled = enabled }).Clean() });
        on.Checked += (_, _) => Save(true);
        on.Unchecked += (_, _) => Save(false);
        OnFeatureRefresh(Show);
    }
}
