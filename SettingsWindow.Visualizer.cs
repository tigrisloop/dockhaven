using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the music visualizer, one switch.</summary>
public partial class SettingsWindow
{
    private void BuildVisualizerPanel(StackPanel panel)
    {
        var on = new CheckBox();
        on.SetResourceReference(StyleProperty, "SettingsSwitch");
        AutomationProperties.SetName(on, UiText.Get("VisualizerSetting"));
        AutomationProperties.SetHelpText(on, UiText.Get("VisualizerHelp"));
        DockPanel.SetDock(on, Dock.Right);
        // Not Click: Narrator's toggle does not raise it.
        on.Checked += (_, _) => Change(true);
        on.Unchecked += (_, _) => Change(false);
        var label = new TextBlock { Text = UiText.Get("VisualizerSetting") };
        label.SetResourceReference(StyleProperty, "SettingsRowLabel");
        var row = new Border { Child = new DockPanel { Children = { on, label } } };
        row.SetResourceReference(StyleProperty, "SettingsRow");
        panel.Children.Add(row);

        var help = new TextBlock { Text = UiText.Get("VisualizerHelp"), TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
        help.SetResourceReference(ForegroundProperty, "TextSecondary");
        panel.Children.Add(help);

        bool Saved() => _preferences.Current.Visualizer?.Enabled == true;
        // Only a real change is written: setting the switch while the place is built raises its events too.
        void Change(bool enabled)
        {
            if (enabled != Saved()) SaveFeature(s => s with { Visualizer = (s.Visualizer ?? new()) with { Enabled = enabled } });
        }
        void Show() => on.IsChecked = Saved();
        OnFeatureRefresh(Show);
        Show();
    }
}
