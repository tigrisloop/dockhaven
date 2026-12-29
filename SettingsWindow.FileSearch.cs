using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the Windows index, Everything and Dockhaven's own list of names in Quick Search, and the folders whose files it never shows.</summary>
public partial class SettingsWindow
{
    private Action? _fileNamesChanged;

    private void BuildFileSearchPanel(StackPanel panel)
    {
        var refresh = FileSearchControls(panel, () => _preferences.Current.FileSearch ?? new(),
            change => SaveFeature(s => s with { FileSearch = change(s.FileSearch ?? new()).Clean() }),
            () =>
            {
                var picker = new Microsoft.Win32.OpenFolderDialog();
                return picker.ShowDialog(this) == true ? picker.FolderName : null;
            },
            WindowsSearchIndex.OpenSettings, FileNameIndex.Shared);
        OnFeatureRefresh(refresh);
        // The list of names lives longer than this window: one handler, taken off again when the window closes.
        if (_fileNamesChanged is null) Closed += (_, _) => FileNameIndex.Shared.Changed -= _fileNamesChanged;
        else FileNameIndex.Shared.Changed -= _fileNamesChanged;
        _fileNamesChanged = () => Dispatcher.BeginInvoke(refresh);
        FileNameIndex.Shared.Changed += _fileNamesChanged;
    }

    /// <summary>Adds the controls; the returned action sets them again from the saved settings.</summary>
    internal static Action FileSearchControls(StackPanel panel, Func<FileSearchSettings> current,
        Action<Func<FileSearchSettings, FileSearchSettings>> save, Func<string?> pickFolder, Action indexingSettings, FileNameIndex names)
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
        var own = new CheckBox { Content = UiText.Get("FileSearchOwnSwitch"), Margin = new Thickness(0, 12, 0, 0) };
        AutomationProperties.SetName(own, UiText.Get("FileSearchOwnSwitch"));
        var state = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        AutomationProperties.SetLiveSetting(state, AutomationLiveSetting.Polite);
        var delete = Command("FileSearchOwnDelete");
        var refused = false;   // the file could not be removed

        void Show()
        {
            var settings = current();
            box.IsChecked = !settings.Off;
            everything.IsChecked = !settings.EverythingOff;
            // Only when it changed: a new reading of the names must not take the selection away.
            if (!folders.Items.Cast<string>().SequenceEqual(settings.ExcludedFolders))
            {
                folders.Items.Clear();
                foreach (var folder in settings.ExcludedFolders) folders.Items.Add(folder);
            }
            add.IsEnabled = settings.ExcludedFolders.Count < FileSearchSettings.MaxFolders;
            own.IsChecked = settings.OwnIndex;
            var list = names.Read();
            Say(state, refused ? UiText.Get("FileSearchOwnDeleteFailed")
                : list.Scanning ? UiText.Get("FileSearchOwnScanning")
                : list.ScannedUtc is { } read ? UiText.Format("FileSearchOwnStatus", list.Names.ToString("N0", CultureInfo.CurrentCulture),
                    Isolated((list.Bytes / 1048576d).ToString("0.0", CultureInfo.CurrentCulture) + " MB"), Isolated(read.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)))
                : UiText.Get("FileSearchOwnNone"));
            delete.IsEnabled = list.Bytes > 0 || list.Scanning;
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
            // The saved list may name what is in that folder, also while the index is off. After the save: a reading that runs
            // knows the new list by now and does not write the old names back.
            refused = !names.DeleteFile();
            Show();
        };
        remove.Click += (_, _) =>
        {
            if (folders.SelectedItem is not string picked) return;
            save(s => s with { ExcludedFolders = [.. s.ExcludedFolders.Where(folder => folder != picked)] });
            Show();
        };
        indexing.Click += (_, _) => indexingSettings();
        void SwitchedOwn(bool on)
        {
            if (current().OwnIndex == on) return;
            refused = false;
            save(s => s with { OwnIndex = on });
            Show();
        }
        own.Checked += (_, _) => SwitchedOwn(true);
        own.Unchecked += (_, _) => SwitchedOwn(false);
        delete.Click += (_, _) =>
        {
            // Off first: a list that stayed on would be made again at once.
            if (current().OwnIndex) save(s => s with { OwnIndex = false });
            if (current().OwnIndex) return;   // not saved, and said so: the index stays on, with its list
            refused = !names.Delete();
            Show();
        };

        panel.Children.Add(box);
        panel.Children.Add(Help("FileSearchHelp"));
        panel.Children.Add(everything);
        panel.Children.Add(new TextBlock { Text = UiText.Get("FileSearchExcluded"), Margin = new Thickness(0, 4, 0, 6) });
        panel.Children.Add(folders);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Children = { add, remove } });
        panel.Children.Add(Help("FileSearchExcludedHelp"));
        panel.Children.Add(indexing);
        panel.Children.Add(own);
        panel.Children.Add(Help("FileSearchOwnHelp"));
        panel.Children.Add(state);
        panel.Children.Add(delete);
        Show();
        return Show;

        // Left-to-right marks, so a date or a size is not reordered inside Arabic text.
        static string Isolated(string value) => "\u200E" + value + "\u200E";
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
