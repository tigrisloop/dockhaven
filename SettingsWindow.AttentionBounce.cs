using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the hop of a dock icon when its app asks for attention, off at first.</summary>
public partial class SettingsWindow
{
    private void BuildAttentionBouncePanel(StackPanel panel)
    {
        var on = new CheckBox();
        on.SetResourceReference(StyleProperty, "SettingsSwitch");
        AutomationProperties.SetName(on, UiText.Get("AttentionBounceSetting"));
        AutomationProperties.SetHelpText(on, UiText.Get("AttentionBounceHelp"));
        DockPanel.SetDock(on, Dock.Right);
        var label = new TextBlock { Text = UiText.Get("AttentionBounceSetting") };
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
        Help(UiText.Get("AttentionBounceHelp"));
        var refused = Help(UiText.Get("AttentionBounceUnavailable"));
        void Show()
        {
            on.IsChecked = _preferences.Current.AttentionBounce?.Enabled == true;
            refused.Visibility = (Application.Current as App)?.FlashesRefused == true ? Visibility.Visible : Visibility.Collapsed;
        }
        Show();
        // Not Click: Narrator's toggle does not raise it. Saving reaches the watcher first, so a refusal shows at once.
        void Save(bool enabled)
        {
            SaveFeature(s => s with { AttentionBounce = ((s.AttentionBounce ?? new()) with { Enabled = enabled }).Clean() });
            Show();
        }
        on.Checked += (_, _) => Save(true);
        on.Unchecked += (_, _) => Save(false);
        OnFeatureRefresh(Show);
    }
}
