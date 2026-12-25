using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the island's own switch (<see cref="Models.DockSettings.Island"/>), off at first.</summary>
public partial class SettingsWindow
{
    private void BuildLiveActivitiesPanel(StackPanel panel)
    {
        var on = new CheckBox { IsChecked = _preferences.Current.Island };
        on.SetResourceReference(StyleProperty, "SettingsSwitch");
        AutomationProperties.SetName(on, UiText.Get("IslandSetting"));
        AutomationProperties.SetHelpText(on, UiText.Get("IslandSettingHelp"));
        DockPanel.SetDock(on, Dock.Right);
        // Not Click: Narrator's toggle does not raise it.
        on.Checked += (_, _) => SaveFeature(s => s with { Island = true });
        on.Unchecked += (_, _) => SaveFeature(s => s with { Island = false });

        var label = new TextBlock { Text = UiText.Get("IslandSetting") };
        label.SetResourceReference(StyleProperty, "SettingsRowLabel");
        var row = new Border { Child = new DockPanel { Children = { on, label } } };
        row.SetResourceReference(StyleProperty, "SettingsRow");
        panel.Children.Add(row);

        TextBlock Help(string text)
        {
            var help = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
            help.SetResourceReference(ForegroundProperty, "TextSecondary");
            panel.Children.Add(help);
            return help;
        }
        Help(UiText.Get("IslandSettingHelp"));
        // The keyboard way in starts with the dock keyboard's shortcut, which the user can change or give away.
        var keys = Help("");
        void Show()
        {
            on.IsChecked = _preferences.Current.Island;
            var chord = ShortcutActions.Shown("dockkeys", _preferences.Current);
            keys.Text = chord is { } shown ? UiText.Format("LiveActivitiesKeysHelp", shown.Display) : "";
            keys.Visibility = chord is null ? Visibility.Collapsed : Visibility.Visible;
        }
        OnFeatureRefresh(Show);
        Show();
    }
}
