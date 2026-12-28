using System.Windows;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings, Windows: where picture in picture is opened, and its two shortcuts. It has no switch: it runs only while a window is pinned.</summary>
public partial class SettingsWindow
{
    private void BuildPipPanel(StackPanel panel)
    {
        var help = new TextBlock { Text = UiText.Format("Pip_Help", PipHost.Limit), TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
        help.SetResourceReference(ForegroundProperty, "TextSecondary");
        panel.Children.Add(help);
        var app = (App)Application.Current;
        var rows = new[] { "pip", "pipclick" }
            .Select(id => new ShortcutRecorderBox(id, () => _preferences.Current, change => SaveFeature(change), () => app.Shortcuts)
                { Margin = new Thickness(0, 0, 0, 8) }).ToList();
        rows.ForEach(row => panel.Children.Add(row));
        OnFeatureRefresh(() => rows.ForEach(row => row.Refresh()));
    }
}
