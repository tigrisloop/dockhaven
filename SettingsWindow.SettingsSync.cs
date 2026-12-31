using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the sync folder, what the last look at it found, and the choice when both sides changed.</summary>
public partial class SettingsWindow
{
    private Action? _syncShown;

    private void BuildSettingsSyncPanel(StackPanel panel)
    {
        var host = SettingsSyncHost.Current;
        var toggle = new CheckBox { Content = UiText.Get("SyncSetting"), Margin = new Thickness(0, 0, 0, 4) };
        AutomationProperties.SetName(toggle, UiText.Get("SyncSetting"));
        var help = new TextBlock { Text = UiText.Get("SyncHelp"), TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(0, 0, 0, 8) };
        var folder = new TextBlock { TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6) };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);

        Button Make(string key)
        {
            var button = new Button { Content = UiText.Get(key), Margin = new Thickness(0, 0, 8, 4) };
            AutomationProperties.SetName(button, UiText.Get(key));
            return button;
        }
        var (choose, now, take, mine) = (Make("SyncChooseFolder"), Make("SyncNow"), Make("SyncTakeFolder"), Make("SyncKeepMine"));

        void Show()
        {
            var settings = _preferences.Current.SettingsSync ?? new();
            var on = settings is { Enabled: true, Folder: not null };
            var last = on ? host?.Last : null;
            var choice = last is { Problem: SyncProblem.None, Step: SyncStep.Take or SyncStep.Ask };
            toggle.IsChecked = settings.Enabled;
            folder.Text = settings.Folder ?? UiText.Get("SyncNoFolder");
            // A path reads left to right in every language.
            if (settings.Folder is null) folder.ClearValue(FrameworkElement.FlowDirectionProperty);
            else folder.FlowDirection = FlowDirection.LeftToRight;
            status.Text = on && host is not null ? SettingsSync.Describe(last) : "";
            status.Visibility = status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            now.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            take.Visibility = choice ? Visibility.Visible : Visibility.Collapsed;
            mine.Visibility = choice || last?.Problem == SyncProblem.Damaged ? Visibility.Visible : Visibility.Collapsed;
        }

        void Save(Func<SettingsSyncSettings, SettingsSyncSettings> change)
        {
            SaveFeature(s => s with { SettingsSync = change(s.SettingsSync ?? new()).Clean() });
            Show();
        }

        toggle.Checked += (_, _) => { if (_preferences.Current.SettingsSync?.Enabled != true) Save(s => s with { Enabled = true }); };
        toggle.Unchecked += (_, _) => { if (_preferences.Current.SettingsSync?.Enabled == true) Save(s => s with { Enabled = false }); };
        choose.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog();
            if (dialog.ShowDialog(this) == true) Save(s => s with { Folder = dialog.FolderName });
        };
        now.Click += async (_, _) => { if (host is not null) await host.CheckNow(); };
        mine.Click += async (_, _) => { if (host is not null) await host.KeepThisPc(); };
        take.Click += async (_, _) =>
        {
            if (host is null || MessageBox.Show(this, UiText.Get("SyncTakeAsk"), "Dockhaven", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            if (await host.Take(((App)Application.Current).TryRestart) is { } failed) ShowResult(failed, error: true);
        };

        panel.Children.Add(toggle);
        panel.Children.Add(help);
        panel.Children.Add(folder);
        panel.Children.Add(new WrapPanel { Children = { choose, now } });
        panel.Children.Add(status);
        panel.Children.Add(new WrapPanel { Children = { take, mine } });
        Show();
        OnFeatureRefresh(Show);
        if (host is null) return;
        // The host outlives the window, and this runs again after a language change.
        if (_syncShown is null) Closed += (_, _) => host.Updated -= _syncShown;
        else host.Updated -= _syncShown;
        host.Updated += _syncShown = Show;
    }
}
