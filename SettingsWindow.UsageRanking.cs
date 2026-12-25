using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the one usage switch and Clear button, for Quick Search, the Start menu and the app screen.</summary>
public partial class SettingsWindow
{
    private void BuildUsageRankingPanel(StackPanel panel)
    {
        var box = UsageRankingControls(panel, _preferences.Current.UsageRanking?.Off != true,
            on => SaveFeature(s => s with { UsageRanking = ((s.UsageRanking ?? new()) with { Off = !on }).Clean() }),
            () =>
            {
                var cleared = AppUsage.Clear();
                ShowResult(UiText.Get(cleared ? "UsageRankingCleared" : "UsageRankingClearFailed"), error: !cleared);
            });
        OnFeatureRefresh(() => box.IsChecked = _preferences.Current.UsageRanking?.Off != true);
    }

    internal static CheckBox UsageRankingControls(StackPanel panel, bool on, Action<bool> switched, Action clear)
    {
        var box = new CheckBox { Content = UiText.Get("UsageRankingSwitch"), IsChecked = on };
        AutomationProperties.SetName(box, UiText.Get("UsageRankingSwitch"));
        box.Checked += (_, _) => switched(true);
        box.Unchecked += (_, _) => switched(false);
        var help = new TextBlock { Text = UiText.Get("UsageRankingHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 8) };
        help.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        help.SetResourceReference(TextBlock.FontSizeProperty, "TextSizeCaption");
        var button = new Button { Content = UiText.Get("UsageRankingClear"), HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(button, UiText.Get("UsageRankingClear"));
        button.Click += (_, _) => clear();
        panel.Children.Add(box);
        panel.Children.Add(help);
        panel.Children.Add(button);
        return box;
    }
}
