using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings, Smart Dock Profiles: a switch, the profiles (use now / delete), and the rules that choose one by display, Wi-Fi name or time.</summary>
public partial class SettingsWindow
{
    private DockProfileSettings ProfilesNow => DockProfileLogic.Clean(_preferences.Current.DockProfiles);

    private void SaveProfiles(DockProfileSettings value)
    {
        _preferences.Save(_preferences.Current with { DockProfiles = DockProfileLogic.Clean(value) });
        ShowProfiles();
    }

    private void ShowProfiles()
    {
        ProfilesPanel.Children.Clear();
        var now = ProfilesNow;
        var on = new CheckBox { Content = UiText.Get("ProfilesOn"), IsChecked = now.Enabled, Margin = new Thickness(0, 8, 0, 4) };
        AutomationProperties.SetName(on, UiText.Get("ProfilesOn"));
        on.Click += (_, _) => SaveProfiles(ProfilesNow with { Enabled = on.IsChecked == true });
        ProfilesPanel.Children.Add(on);

        // New profile from the shortcuts on the dock now.
        var addRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var name = new TextBox { Width = 160, MaxLength = 40, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetName(name, UiText.Get("ProfilesName"));
        var add = new Button { Content = UiText.Get("ProfilesAdd") };
        add.SetResourceReference(StyleProperty, "SettingsButton");
        AutomationProperties.SetName(add, UiText.Get("ProfilesAdd"));
        add.Click += (_, _) =>
        {
            var title = name.Text.Trim();
            if (title.Length == 0 || now.Profiles?.Any(p => p.Name == title) == true) return;
            var profiles = (ProfilesNow.Profiles ?? []).Append(new DockProfile(title, _preferences.Current.Shortcuts ?? [])).ToList();
            SaveProfiles(ProfilesNow with { Profiles = profiles, Active = ProfilesNow.Active.Length == 0 ? title : ProfilesNow.Active });
        };
        addRow.Children.Add(name);
        addRow.Children.Add(add);
        ProfilesPanel.Children.Add(addRow);

        foreach (var profile in now.Profiles ?? [])
        {
            var active = profile.Name == now.Active;
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var delete = new Button { Content = UiText.Get("ProfilesDelete"), Margin = new Thickness(6, 0, 0, 0), IsEnabled = !active };
            delete.SetResourceReference(StyleProperty, "SettingsButton");
            AutomationProperties.SetName(delete, UiText.Get("ProfilesDelete") + ": " + profile.Name);
            delete.Click += (_, _) =>
            {
                if (MessageBox.Show(this, UiText.Format("ProfilesDeleteConfirm", profile.Name), Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                SaveProfiles(ProfilesNow with { Profiles = ProfilesNow.Profiles!.Where(p => p.Name != profile.Name).ToList() });
            };
            var use = new Button { Content = UiText.Get(active ? "ProfilesActive" : "ProfilesUse"), IsEnabled = !active };
            use.SetResourceReference(StyleProperty, "SettingsButton");
            AutomationProperties.SetName(use, UiText.Get("ProfilesUse") + ": " + profile.Name);
            use.Click += (_, _) => { ((App)Application.Current).DockProfiles?.Apply(profile.Name); ShowProfiles(); };
            DockPanel.SetDock(delete, Dock.Right);
            DockPanel.SetDock(use, Dock.Right);
            row.Children.Add(delete);
            row.Children.Add(use);
            row.Children.Add(new TextBlock { Text = profile.Name + "  (" + UiText.Format("ProfilesPins", (active ? _preferences.Current.Shortcuts?.Count : profile.Shortcuts?.Count) ?? 0) + ")", VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            ProfilesPanel.Children.Add(row);
        }
        if ((now.Profiles?.Count ?? 0) == 0) return;

        // The rules: shown as sentences so the user sees what will happen.
        ProfilesPanel.Children.Add(new TextBlock { Text = UiText.Get("ProfilesRules"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 2) });
        foreach (var rule in now.Rules ?? [])
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
            var remove = new Button { Content = UiText.Get("ProfilesDelete") };
            remove.SetResourceReference(StyleProperty, "SettingsButton");
            AutomationProperties.SetName(remove, UiText.Get("ProfilesDelete") + ": " + Describe(rule));
            remove.Click += (_, _) => SaveProfiles(ProfilesNow with { Rules = ProfilesNow.Rules!.Where(r => r != rule).ToList() });
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(new TextBlock { Text = Describe(rule), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            ProfilesPanel.Children.Add(row);
        }
        var displays = Displays.Read();
        var newRule = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var profileBox = new ComboBox { ItemsSource = now.Profiles!.Select(p => p.Name).ToList(), SelectedIndex = 0, MinWidth = 110, Margin = new Thickness(0, 0, 6, 0) };
        var kindBox = new ComboBox { ItemsSource = DockProfileLogic.Kinds.Select(k => UiText.Get("ProfilesKind_" + k)).ToList(), SelectedIndex = 0, MinWidth = 110, Margin = new Thickness(0, 0, 6, 0) };
        var valueBox = new TextBox { Width = 150, MaxLength = 100, Margin = new Thickness(0, 0, 6, 0) };
        var hint = new TextBlock { Opacity = .7, FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
        void Hint() => hint.Text = kindBox.SelectedIndex switch
        {
            0 => UiText.Get("ProfilesHintDisplay") + " " + string.Join(", ", displays.Select(d => d.Id + " = " + d.Key)),
            1 => UiText.Get("ProfilesHintWifi"),
            _ => UiText.Get("ProfilesHintTime")
        };
        kindBox.SelectionChanged += (_, _) => Hint();
        Hint();
        AutomationProperties.SetName(profileBox, UiText.Get("ProfilesRuleProfile"));
        AutomationProperties.SetName(kindBox, UiText.Get("ProfilesRuleKind"));
        AutomationProperties.SetName(valueBox, UiText.Get("ProfilesRuleValue"));
        var addRule = new Button { Content = UiText.Get("ProfilesAddRule") };
        addRule.SetResourceReference(StyleProperty, "SettingsButton");
        AutomationProperties.SetName(addRule, UiText.Get("ProfilesAddRule"));
        addRule.Click += (_, _) =>
        {
            if (profileBox.SelectedItem is not string target || kindBox.SelectedIndex < 0 || valueBox.Text.Trim().Length == 0) return;
            var rule = new ProfileRule(target, DockProfileLogic.Kinds[kindBox.SelectedIndex], valueBox.Text.Trim());
            if (rule.Kind == "time" && !DockProfileLogic.ValidTime(rule.Value)) { MessageBox.Show(this, UiText.Get("ProfilesHintTime"), Title); return; }
            // The user sees the rule in words and confirms it before it can change the dock.
            if (MessageBox.Show(this, UiText.Format("ProfilesConfirmRule", Describe(rule)), Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            SaveProfiles(ProfilesNow with { Rules = (ProfilesNow.Rules ?? []).Append(rule).ToList() });
        };
        newRule.Children.Add(profileBox);
        newRule.Children.Add(kindBox);
        newRule.Children.Add(valueBox);
        newRule.Children.Add(addRule);
        ProfilesPanel.Children.Add(newRule);
        ProfilesPanel.Children.Add(hint);
    }

    private static string Describe(ProfileRule rule) => UiText.Format("ProfilesRuleText", UiText.Get("ProfilesKind_" + rule.Kind), rule.Value, rule.Profile);
}
