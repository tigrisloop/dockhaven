using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the island's own switch (<see cref="Models.DockSettings.Island"/>) and those of its watched sources, all off at first.</summary>
public partial class SettingsWindow
{
    private void BuildLiveActivitiesPanel(StackPanel panel)
    {
        CheckBox Switch(string key, Action<bool> save)
        {
            var box = new CheckBox();
            box.SetResourceReference(StyleProperty, "SettingsSwitch");
            AutomationProperties.SetName(box, UiText.Get(key));
            AutomationProperties.SetHelpText(box, UiText.Get(key + "Help"));
            DockPanel.SetDock(box, Dock.Right);
            // Not Click: Narrator's toggle does not raise it.
            box.Checked += (_, _) => save(true);
            box.Unchecked += (_, _) => save(false);

            var label = new TextBlock { Text = UiText.Get(key) };
            label.SetResourceReference(StyleProperty, "SettingsRowLabel");
            var row = new Border { Child = new DockPanel { Children = { box, label } } };
            row.SetResourceReference(StyleProperty, "SettingsRow");
            if (panel.Children.Count > 0) row.Margin = new Thickness(0, 14, 0, 0); // apart from the help above
            panel.Children.Add(row);
            return box;
        }
        void Save(Func<LiveActivitiesSettings, LiveActivitiesSettings> change) =>
            SaveFeature(s => s with { LiveActivities = change(s.LiveActivities ?? new()).Clean() });

        TextBlock Help(string text)
        {
            var help = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
            help.SetResourceReference(ForegroundProperty, "TextSecondary");
            panel.Children.Add(help);
            return help;
        }

        var on = Switch("IslandSetting", value => SaveFeature(s => s with { Island = value }));
        Help(UiText.Get("IslandSettingHelp"));
        // The keyboard way in starts with the dock keyboard's shortcut, which the user can change or give away.
        var keys = Help("");

        var claude = Switch("LiveActivitiesClaudeSetting", value => Save(s => s with { ClaudeCode = value }));
        Help(UiText.Get("LiveActivitiesClaudeSettingHelp"));
        var downloads = Switch("LiveActivitiesDownloadsSetting", value => Save(s => s with { Downloads = value }));
        Help(UiText.Get("LiveActivitiesDownloadsSettingHelp"));

        void Show()
        {
            on.IsChecked = _preferences.Current.Island;
            claude.IsChecked = _preferences.Current.LiveActivities?.ClaudeCode == true;
            downloads.IsChecked = _preferences.Current.LiveActivities?.Downloads == true;
            var chord = ShortcutActions.Shown("dockkeys", _preferences.Current);
            keys.Text = chord is { } shown ? UiText.Format("LiveActivitiesKeysHelp", shown.Display) : "";
            keys.Visibility = chord is null ? Visibility.Collapsed : Visibility.Visible;
        }
        OnFeatureRefresh(Show);
        Show();
    }
}
