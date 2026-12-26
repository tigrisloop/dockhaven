using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the switch and Clear button of Quick Search's recent searches. Pins are made and removed in Quick Search.</summary>
public partial class SettingsWindow
{
    private void BuildQuickSearchShelfPanel(StackPanel panel)
    {
        var box = QuickSearchShelfControls(panel, _preferences.Current.QuickSearchShelf?.KeepHistory == true, QuickSearchHistory.Shared,
            on => SaveFeature(s => s with { QuickSearchShelf = ((s.QuickSearchShelf ?? new()) with { KeepHistory = on }).Clean() }),
            cleared => ShowResult(UiText.Get(cleared ? "QuickSearchShelfCleared" : "QuickSearchShelfClearFailed"), error: !cleared));
        OnFeatureRefresh(() => box.IsChecked = _preferences.Current.QuickSearchShelf?.KeepHistory == true);
    }

    /// <summary>Switching the history off removes what was kept.</summary>
    internal static CheckBox QuickSearchShelfControls(StackPanel panel, bool on, QuickSearchHistory history, Action<bool> switched, Action<bool> cleared)
    {
        var box = new CheckBox { Content = UiText.Get("QuickSearchShelfHistory"), IsChecked = on };
        AutomationProperties.SetName(box, UiText.Get("QuickSearchShelfHistory"));
        box.Checked += (_, _) => switched(true);
        box.Unchecked += (_, _) =>
        {
            switched(false);
            if (!history.Clear()) cleared(false);
        };
        var help = new TextBlock { Text = UiText.Get("QuickSearchShelfHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 8) };
        help.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        help.SetResourceReference(TextBlock.FontSizeProperty, "TextSizeCaption");
        var button = new Button { Content = UiText.Get("QuickSearchShelfClear"), HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(button, UiText.Get("QuickSearchShelfClear"));
        button.Click += (_, _) => cleared(history.Clear());
        panel.Children.Add(box);
        panel.Children.Add(help);
        panel.Children.Add(button);
        return box;
    }
}
