using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: where the window commands are, the way to their shortcuts, and which keys were left to PowerToys FancyZones.</summary>
public partial class SettingsWindow
{
    private void BuildWindowCommandsPanel(StackPanel panel)
    {
        TextBlock Note(string text)
        {
            var note = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
            note.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            panel.Children.Add(note);
            return note;
        }
        Note(UiText.Get("WindowCommands_Help"));
        var keys = new Button { Content = UiText.Get("WindowCommands_SetKeys"), HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 0, 8) };
        keys.Click += (_, _) => SelectFeature("Hotkeys");
        panel.Children.Add(keys);
        var left = Note("");
        AutomationProperties.SetLiveSetting(left, AutomationLiveSetting.Polite);
        var shortcuts = (Application.Current as App)?.Shortcuts;
        void Show()
        {
            left.Text = FancyZonesNote(_preferences.Current, shortcuts?.LeftToFancyZones ?? []);
            left.Visibility = left.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        shortcuts?.Sync(); // FancyZones may have been started or closed since the keys were registered
        Show();
        OnFeatureRefresh(Show);
    }

    /// <summary>The line that names the commands whose keys were left to FancyZones, or "" when there are none.</summary>
    internal static string FancyZonesNote(DockSettings settings, IReadOnlyCollection<string> left)
    {
        var rows = ShortcutActions.All.Where(action => left.Contains(action.Id))
            // The keys are held together left to right, also inside an Arabic or Hebrew line.
            .Select(action => $"{action.Title()} \u202A({ShortcutActions.ChordOf(settings, action)?.Display})\u202C").ToList();
        return rows.Count == 0 ? "" : UiText.Format("WindowCommands_FancyZones", string.Join("\n", rows));
    }
}
