using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings, Tools: the desktop shelves, off at first.</summary>
public partial class SettingsWindow
{
    private void BuildDeskShelvesPanel(StackPanel panel) =>
        OnFeatureRefresh(DeskShelfControls(panel, () => _preferences.Current.DeskShelves ?? new(),
            change => SaveFeature(s => s with { DeskShelves = change(s.DeskShelves ?? new()).Clean() }),
            () => ((App)Application.Current).DeskShelves?.New()));

    /// <summary>Fills <paramref name="panel"/>; what comes back sets the controls again from what is saved.</summary>
    internal static Action DeskShelfControls(Panel panel, Func<DeskShelvesSettings> current,
        Action<Func<DeskShelvesSettings, DeskShelvesSettings>> change, Action create)
    {
        var on = new CheckBox();
        on.SetResourceReference(FrameworkElement.StyleProperty, "SettingsSwitch");
        AutomationProperties.SetName(on, UiText.Get("DeskShelfSwitch"));
        AutomationProperties.SetHelpText(on, UiText.Get("DeskShelfSwitchHelp"));
        DockPanel.SetDock(on, Dock.Right);
        var label = new TextBlock { Text = UiText.Get("DeskShelfSwitch") };
        label.SetResourceReference(FrameworkElement.StyleProperty, "SettingsRowLabel");
        var row = new Border { Child = new DockPanel { Children = { on, label } } };
        row.SetResourceReference(FrameworkElement.StyleProperty, "SettingsRow");
        panel.Children.Add(row);

        var help = new TextBlock { Text = UiText.Get("DeskShelfSwitchHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 6, 2, 10) };
        help.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        help.SetResourceReference(TextBlock.FontSizeProperty, "TextSizeCaption");
        panel.Children.Add(help);

        // The only way back after the last shelf was removed.
        var make = new Button { Content = UiText.Get("DeskShelfNew"), HorizontalAlignment = HorizontalAlignment.Left };
        make.Click += (_, _) => create();
        panel.Children.Add(make);

        void Show() => on.IsChecked = make.IsEnabled = current().Enabled;
        Show();
        // Not Click: Narrator's toggle does not raise it.
        void Save(bool enabled)
        {
            change(s => s with { Enabled = enabled });
            make.IsEnabled = enabled;
        }
        on.Checked += (_, _) => Save(true);
        on.Unchecked += (_, _) => Save(false);
        return Show;
    }
}
