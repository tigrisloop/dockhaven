using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: previewing the selected file with Space in File Explorer and on the desktop, off at first.</summary>
public partial class SettingsWindow
{
    private Func<bool> _peekHoldsSpace = QuickLookHost.PeekHoldsSpace; // a test says what Peek does

    private void BuildQuickLookPanel(StackPanel panel)
    {
        var on = new CheckBox();
        on.SetResourceReference(StyleProperty, "SettingsSwitch");
        AutomationProperties.SetName(on, UiText.Get("QuickLookSetting"));
        AutomationProperties.SetHelpText(on, UiText.Get("QuickLookHelp"));
        DockPanel.SetDock(on, Dock.Right);
        var label = new TextBlock { Text = UiText.Get("QuickLookSetting") };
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
        Help(UiText.Get("QuickLookHelp"));
        var peek = Help(UiText.Get("QuickLookPeek"));
        void Show()
        {
            on.IsChecked = _preferences.Current.QuickLook?.Enabled == true;
            peek.Visibility = _peekHoldsSpace() ? Visibility.Visible : Visibility.Collapsed;
        }
        Show();
        // Not Click: Narrator's toggle does not raise it.
        void Save(bool enabled) => SaveFeature(s => s with { QuickLook = ((s.QuickLook ?? new()) with { Enabled = enabled }).Clean() });
        on.Checked += (_, _) => Save(true);
        on.Unchecked += (_, _) => Save(false);
        OnFeatureRefresh(Show);
    }
}
