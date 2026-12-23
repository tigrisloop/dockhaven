using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the places of the features that have a file of their own (<see cref="FeaturePages"/>). An empty place stays hidden, and so does a tab without any.</summary>
public partial class SettingsWindow
{
    private readonly Dictionary<string, StackPanel> _featurePanels = [];

    private (StackPanel Host, TabItem? OwnTab, TabItem Tab) FeatureTab(string tab) => tab switch
    {
        "Keyboard" => (KeyboardFeatures, KeyboardTab, KeyboardTab),
        "Mars" => (MarsFeatures, MarsTab, MarsTab),
        "Windows" => (WindowsFeatures, WindowsTab, WindowsTab),
        "Tools" => (ToolsFeatures, ToolsTab, ToolsTab),
        "Appearance" => (AppearanceFeatures, null, AppearanceTab),
        "Widgets" => (WidgetsFeatures, null, WidgetsTab),
        "DockExtras" => (DockExtrasFeatures, null, DockExtrasTab),
        _ => (GeneralFeatures, null, GeneralTab)
    };

    /// <summary>Builds every feature place anew (when the window opens and when the language changes).</summary>
    private void BuildFeaturePanels()
    {
        _featurePanels.Clear();
        foreach (var host in FeaturePages.All.Select(page => FeatureTab(page.Tab)).Distinct())
        {
            host.Host.Children.Clear();
            if (host.OwnTab is { } tab) tab.Visibility = Visibility.Collapsed;
        }
        foreach (var page in FeaturePages.All)
        {
            if (page.Builder is not { } build) continue;
            var content = new StackPanel();
            build.Invoke(this, [content]);
            if (content.Children.Count == 0) continue;
            var (host, ownTab, _) = FeatureTab(page.Tab);
            var title = new TextBlock { Text = page.Title, Style = (Style)FindResource("SettingsHeading"), Margin = new Thickness(0, host.Children.Count == 0 && ownTab is not null ? 0 : 20, 0, 8) };
            AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
            var place = new StackPanel { Name = "Feature" + page.Id, Children = { title, content } };
            host.Children.Add(place);
            _featurePanels[page.Id] = place;
            if (ownTab is not null) ownTab.Visibility = Visibility.Visible;
        }
    }

    /// <summary>Shows a feature's place: its tab, scrolled to it, with the keyboard focus on its first control.</summary>
    internal void SelectFeature(string id)
    {
        if (FeaturePages.ById(id) is not { } page || !_featurePanels.TryGetValue(page.Id, out var place)) return;
        SettingsTabs.SelectedItem = FeatureTab(page.Tab).Tab;
        Dispatcher.BeginInvoke(() =>
        {
            place.BringIntoView();
            place.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }
}
