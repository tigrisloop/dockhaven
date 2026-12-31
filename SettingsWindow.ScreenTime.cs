using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the screen time switch, off at first, the window with the figures, and the one-click clear.</summary>
public partial class SettingsWindow
{
    private void BuildScreenTimePanel(StackPanel panel)
    {
        var on = new CheckBox();
        on.SetResourceReference(StyleProperty, "SettingsSwitch");
        AutomationProperties.SetName(on, UiText.Get("ScreenTimeSwitch"));
        AutomationProperties.SetHelpText(on, UiText.Get("ScreenTimeHelp"));
        DockPanel.SetDock(on, Dock.Right);
        var label = new TextBlock { Text = UiText.Get("ScreenTimeSwitch") };
        label.SetResourceReference(StyleProperty, "SettingsRowLabel");
        var row = new Border { Child = new DockPanel { Children = { on, label } } };
        row.SetResourceReference(StyleProperty, "SettingsRow");
        panel.Children.Add(row);

        var help = new TextBlock { Text = UiText.Get("ScreenTimeHelp"), TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 8) };
        help.SetResourceReference(ForegroundProperty, "TextSecondary");
        panel.Children.Add(help);

        var buttons = new WrapPanel();
        void Button(string key, Action click)
        {
            var button = new Button { Content = UiText.Get(key), Margin = new Thickness(0, 0, 8, 0) };
            AutomationProperties.SetName(button, UiText.Get(key));
            button.Click += (_, _) => click();
            buttons.Children.Add(button);
        }
        Button("ScreenTimeOpen", ScreenTimeWindow.Open);
        Button("ScreenTimeClear", () =>
        {
            var cleared = ScreenTimeStore.Shared.Clear();
            ShowResult(UiText.Get(cleared ? "ScreenTimeCleared" : "ScreenTimeClearFailed"), error: !cleared);
        });
        panel.Children.Add(buttons);

        void Show() => on.IsChecked = _preferences.Current.ScreenTime?.Enabled == true;
        Show();
        on.Checked += (_, _) => SaveFeature(s => s with { ScreenTime = ((s.ScreenTime ?? new()) with { Enabled = true }).Clean() });
        on.Unchecked += (_, _) => SaveFeature(s => s with { ScreenTime = ((s.ScreenTime ?? new()) with { Enabled = false }).Clean() });
        OnFeatureRefresh(Show);
    }
}
