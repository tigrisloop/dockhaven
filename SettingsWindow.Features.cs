using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the places of the features that have a file of their own (<see cref="FeaturePages"/>). A place without a builder stays hidden, and so does a tab without any.</summary>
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

    private readonly HashSet<string> _builtFeatureTabs = [];
    private readonly List<Action> _featureRefreshes = [];
    private bool _refreshingFeatures;

    /// <summary>For a feature's builder: runs when the settings changed elsewhere (a menu, a shortcut) while the window is open. Set the controls again, do not rebuild them.</summary>
    private void OnFeatureRefresh(Action refresh) => _featureRefreshes.Add(refresh);

    /// <summary>For a feature's controls: saves one change at once, on top of what is saved now. Does nothing while the controls are only being set again.</summary>
    private void SaveFeature(Func<DockSettings, DockSettings> change)
    {
        if (_refreshingFeatures) return;
        if (_preferences.Save(change(_preferences.Current)) is not { } error) return;
        ShowResult(UiText.LocalizeError(error), error: true);
        RefreshFeatures();   // a control the person has just moved would otherwise show what was not saved
    }

    private void RefreshFeatures()
    {
        if (_refreshingFeatures) return;
        _refreshingFeatures = true;
        try { foreach (var refresh in _featureRefreshes.ToList()) refresh(); }
        finally { _refreshingFeatures = false; }
    }

    /// <summary>Starts anew (when the window opens and when the language changes): shows the tabs that have something and builds the open one. The others are built when they are first opened.</summary>
    private void BuildFeaturePanels()
    {
        _featurePanels.Clear();
        _featureRefreshes.Clear();
        _builtFeatureTabs.Clear();
        SettingsTabs.SelectionChanged -= FeatureTab_Selected;
        SettingsTabs.SelectionChanged += FeatureTab_Selected;
        foreach (var pages in FeaturePages.All.GroupBy(page => page.Tab))
        {
            var (host, ownTab, _) = FeatureTab(pages.Key);
            host.Children.Clear();
            if (ownTab is not null) ownTab.Visibility = pages.Any(page => page.Builder is not null) ? Visibility.Visible : Visibility.Collapsed;
        }
        BuildOpenFeatureTab();
    }

    private void FeatureTab_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource == SettingsTabs) BuildOpenFeatureTab(); // the lists inside a page raise the same event
    }

    private void BuildOpenFeatureTab()
    {
        foreach (var tab in FeaturePages.All.Select(page => page.Tab).Distinct())
            if (FeatureTab(tab).Tab == SettingsTabs.SelectedItem) BuildFeatureTab(tab);
    }

    private void BuildFeatureTab(string tab)
    {
        if (!_builtFeatureTabs.Add(tab)) return;
        var (host, ownTab, _) = FeatureTab(tab);
        foreach (var page in FeaturePages.All.Where(page => page.Tab == tab))
        {
            if (page.Builder is not { } build) continue;
            var content = new StackPanel();
            build.Invoke(this, [content]);
            System.Diagnostics.Debug.Assert(content.Children.Count > 0, page.Id + " built nothing: say why it is not available here");
            var title = new TextBlock { Text = page.Title, Style = (Style)FindResource("SettingsHeading"), Margin = new Thickness(0, host.Children.Count == 0 && ownTab is not null ? 0 : 20, 0, 8) };
            AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
            var place = new StackPanel { Name = "Feature" + page.Id, Children = { title, content } };
            host.Children.Add(place);
            _featurePanels[page.Id] = place;
        }
    }

    /// <summary>Shows a feature's place: its tab, scrolled to it, with the keyboard focus on its first control.</summary>
    internal void SelectFeature(string id)
    {
        if (FeaturePages.ById(id) is not { Builder: not null } page) return;
        SettingsTabs.SelectedItem = FeatureTab(page.Tab).Tab;
        BuildFeatureTab(page.Tab);
        var place = _featurePanels[page.Id];
        Dispatcher.BeginInvoke(() =>
        {
            place.BringIntoView();
            place.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }
}
