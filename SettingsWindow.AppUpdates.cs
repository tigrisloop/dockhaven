using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the weekly check for app updates (off at first) and the way to the window.</summary>
public partial class SettingsWindow
{
    private void BuildAppUpdatesPanel(StackPanel panel)
    {
        var on = new CheckBox();
        on.SetResourceReference(StyleProperty, "SettingsSwitch");
        AutomationProperties.SetName(on, UiText.Get("AppUpdatesWeekly"));
        AutomationProperties.SetHelpText(on, UiText.Get("AppUpdatesWeeklyHelp"));
        DockPanel.SetDock(on, Dock.Right);
        var label = new TextBlock { Text = UiText.Get("AppUpdatesWeekly") };
        label.SetResourceReference(StyleProperty, "SettingsRowLabel");
        var row = new Border { Child = new DockPanel { Children = { on, label } } };
        row.SetResourceReference(StyleProperty, "SettingsRow");
        panel.Children.Add(row);

        var help = new TextBlock { Text = UiText.Get("AppUpdatesWeeklyHelp"), TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
        help.SetResourceReference(ForegroundProperty, "TextSecondary");
        panel.Children.Add(help);

        var open = new Button { Content = UiText.Get("AppUpdatesOpen"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new(16, 6, 16, 6), Margin = new(0, 8, 0, 0) };
        open.SetResourceReference(StyleProperty, "SettingsButton");
        AutomationProperties.SetName(open, UiText.Get("AppUpdatesOpen"));
        open.Click += (_, _) => AppUpdatesWindow.Open();
        panel.Children.Add(open);

        void Show() => on.IsChecked = _preferences.Current.AppUpdates?.Weekly == true;
        Show();
        // Not Click: Narrator's toggle does not raise it.
        void Save(bool weekly) => SaveFeature(s => s with { AppUpdates = (s.AppUpdates ?? new()) with { Weekly = weekly } });
        on.Checked += (_, _) => Save(true);
        on.Unchecked += (_, _) => Save(false);
        OnFeatureRefresh(Show);
    }
}
