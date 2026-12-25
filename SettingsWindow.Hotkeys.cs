using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings, Keyboard: every shortcut with its keys, and the labels of the four older shortcut switches.</summary>
public partial class SettingsWindow
{
    private void BuildHotkeysPanel(StackPanel panel)
    {
        var help = new TextBlock { Text = UiText.Get("HotkeysHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -4, 0, 12) };
        help.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        panel.Children.Add(help);
        var app = (App)Application.Current;
        var rows = ShortcutActions.All.Select(action =>
            new ShortcutRecorderBox(action.Id, () => _preferences.Current, change => SaveFeature(change), () => app.Shortcuts)).ToList();
        foreach (var row in rows)
        {
            var border = new Border { Child = row };
            border.SetResourceReference(StyleProperty, "SettingsRow");
            panel.Children.Add(border);
        }
        OnFeatureRefresh(() => rows.ForEach(row => row.Refresh()));
    }

    /// <summary>What a switch label puts after its name: the row's keys, or who has them, since they would not work here.</summary>
    internal static string SwitchKeys(Models.DockSettings settings, string id)
    {
        var row = ShortcutActions.Resolve(settings, fullDock: true).First(b => b.Action.Id == id);
        return row.TakenBy is { } owner ? UiText.Format("HotkeysTakenBy", ShortcutActions.ById(owner)!.Title())
            : row.Chord?.Display ?? UiText.Get("HotkeysNone");
    }

    /// <summary>The four switches that were here before name their keys as they are now, also after a change or a new language.</summary>
    private void TrackShortcutLabels()
    {
        void Show()
        {
            foreach (var (box, id) in new[] { (ScreenTextHotkeyToggle, "screentext"), (ColorPickerHotkeyToggle, "colorpicker"), (QuietHotkeyToggle, "quiet"), (StandbyHotkeyToggle, "standby") })
            {
                var text = UiText.Format("HotkeysSwitch", ShortcutActions.ById(id)!.Title(), SwitchKeys(_preferences.Current, id));
                AutomationProperties.SetName(box, text);
                if (FindLogicalChildren<TextBlock>((DependencyObject)box.Parent).FirstOrDefault() is { } label) label.Text = text;
            }
        }
        System.ComponentModel.PropertyChangedEventHandler language = (_, _) => Show();
        EventHandler changed = (_, _) => Show();
        UiText.Current.PropertyChanged += language;
        _preferences.Changed += changed;
        Closed += (_, _) =>
        {
            UiText.Current.PropertyChanged -= language;
            _preferences.Changed -= changed;
        };
        Show();
    }
}
