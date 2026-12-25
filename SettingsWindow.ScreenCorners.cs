using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: rounded screen corners, a switch and the radius.</summary>
public partial class SettingsWindow
{
    private void BuildScreenCornersPanel(StackPanel panel)
    {
        ScreenCornersSettings Now() => _preferences.Current.ScreenCorners ?? new();
        // Only a real change is written: setting the controls while the place is built raises their events too.
        void Change(Func<ScreenCornersSettings, ScreenCornersSettings> change)
        {
            if (change(Now()).Clean() != Now()) SaveFeature(s => s with { ScreenCorners = change(s.ScreenCorners ?? new()).Clean() });
        }

        var on = new CheckBox();
        on.SetResourceReference(StyleProperty, "SettingsSwitch");
        AutomationProperties.SetName(on, UiText.Get("ScreenCornersSetting"));
        AutomationProperties.SetHelpText(on, UiText.Get("ScreenCornersHelp"));
        DockPanel.SetDock(on, Dock.Right);
        // Not Click: Narrator's toggle does not raise it.
        on.Checked += (_, _) => Change(c => c with { Enabled = true });
        on.Unchecked += (_, _) => Change(c => c with { Enabled = false });
        var label = new TextBlock { Text = UiText.Get("ScreenCornersSetting") };
        label.SetResourceReference(StyleProperty, "SettingsRowLabel");
        var row = new Border { Child = new DockPanel { Children = { on, label } } };
        row.SetResourceReference(StyleProperty, "SettingsRow");
        panel.Children.Add(row);

        var radiusLabel = new TextBlock { Text = UiText.Get("ScreenCornersRadius"), Margin = new Thickness(0, 6, 0, 0) };
        var value = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        var slider = new Slider
        {
            Minimum = 1, Maximum = 100, Width = 240, SmallChange = 1, LargeChange = 10, TickFrequency = 1, IsSnapToTickEnabled = true,
            IsMoveToPointEnabled = true
        };
        AutomationProperties.SetName(slider, UiText.Get("ScreenCornersRadius"));
        slider.ValueChanged += (_, e) =>
        {
            value.Text = ((int)e.NewValue).ToString();
            Change(c => c with { Radius = (int)e.NewValue });
        };
        on.Checked += (_, _) => slider.IsEnabled = true;
        on.Unchecked += (_, _) => slider.IsEnabled = false;
        panel.Children.Add(radiusLabel);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { slider, value } });

        var help = new TextBlock { Text = UiText.Get("ScreenCornersHelp"), TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
        help.SetResourceReference(ForegroundProperty, "TextSecondary");
        panel.Children.Add(help);

        void Show()
        {
            var now = Now();
            on.IsChecked = now.Enabled;
            slider.Value = now.Radius;
            value.Text = now.Radius.ToString();
            slider.IsEnabled = now.Enabled;
        }
        OnFeatureRefresh(Show);
        Show();
    }
}
