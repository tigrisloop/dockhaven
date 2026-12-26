using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the Windows index and Everything in Quick Search, and the folders whose files it never shows.</summary>
public partial class SettingsWindow
{
    private void BuildFileSearchPanel(StackPanel panel)
    {
        var refresh = FileSearchControls(panel, () => _preferences.Current.FileSearch ?? new(),
            change => SaveFeature(s => s with { FileSearch = change(s.FileSearch ?? new()).Clean() }),
            () =>
            {
                var picker = new Microsoft.Win32.OpenFolderDialog();
                return picker.ShowDialog(this) == true ? picker.FolderName : null;
            },
            WindowsSearchIndex.OpenSettings);
        OnFeatureRefresh(refresh);
    }

    /// <summary>Adds the controls; the returned action sets them again from the saved settings.</summary>
    internal static Action FileSearchControls(StackPanel panel, Func<FileSearchSettings> current,
        Action<Func<FileSearchSettings, FileSearchSettings>> save, Func<string?> pickFolder, Action indexingSettings)
    {
        var box = new CheckBox { Content = UiText.Get("FileSearchSwitch") };
        var everything = new CheckBox { Content = UiText.Get("FileSearchEverything"), Margin = new Thickness(0, 0, 0, 8) };
        var folders = new ListBox { MaxHeight = 160, FlowDirection = FlowDirection.LeftToRight }; // paths read left to right
        folders.SetResourceReference(Control.BackgroundProperty, "SettingsControl");
        folders.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
        folders.SetResourceReference(Control.BorderBrushProperty, "MenuDivider");
        var add = Command("FileSearchAddFolder");
        var remove = Command("FileSearchRemoveFolder");
        var indexing = Command("FileSearchIndexSettings");
        AutomationProperties.SetName(box, UiText.Get("FileSearchSwitch"));
        AutomationProperties.SetName(everything, UiText.Get("FileSearchEverything"));
        AutomationProperties.SetName(folders, UiText.Get("FileSearchExcluded"));

        void Show()
        {
            var settings = current();
            box.IsChecked = !settings.Off;
            everything.IsChecked = !settings.EverythingOff;
            folders.Items.Clear();
            foreach (var folder in settings.ExcludedFolders) folders.Items.Add(folder);
            add.IsEnabled = settings.ExcludedFolders.Count < FileSearchSettings.MaxFolders;
        }
        void Switched(bool on)
        {
            if (current().Off == on) save(s => s with { Off = !on });
        }
        box.Checked += (_, _) => Switched(true);
        box.Unchecked += (_, _) => Switched(false);
        void SwitchedEverything(bool on)
        {
            if (current().EverythingOff == on) save(s => s with { EverythingOff = !on });
        }
        everything.Checked += (_, _) => SwitchedEverything(true);
        everything.Unchecked += (_, _) => SwitchedEverything(false);
        add.Click += (_, _) =>
        {
            if (pickFolder() is not { } picked) return;
            save(s => (s with { ExcludedFolders = [.. s.ExcludedFolders, picked] }).Clean());
            Show();
        };
        remove.Click += (_, _) =>
        {
            if (folders.SelectedItem is not string picked) return;
            save(s => s with { ExcludedFolders = [.. s.ExcludedFolders.Where(folder => folder != picked)] });
            Show();
        };
        indexing.Click += (_, _) => indexingSettings();

        panel.Children.Add(box);
        panel.Children.Add(Help("FileSearchHelp"));
        panel.Children.Add(everything);
        panel.Children.Add(new TextBlock { Text = UiText.Get("FileSearchExcluded"), Margin = new Thickness(0, 4, 0, 6) });
        panel.Children.Add(folders);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Children = { add, remove } });
        panel.Children.Add(Help("FileSearchExcludedHelp"));
        panel.Children.Add(indexing);
        Show();
        return Show;

        static Button Command(string key)
        {
            var button = new Button { Content = UiText.Get(key), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 8, 0) };
            AutomationProperties.SetName(button, UiText.Get(key));
            return button;
        }
        static TextBlock Help(string key)
        {
            var help = new TextBlock { Text = UiText.Get(key), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 8) };
            help.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            help.SetResourceReference(TextBlock.FontSizeProperty, "TextSizeCaption");
            return help;
        }
    }
}
