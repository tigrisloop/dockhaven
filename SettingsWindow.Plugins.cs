using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings, Plugins: the plugins found in the plugins folder, each off until the user enables it after reading a warning.</summary>
public partial class SettingsWindow
{
    private void ShowPlugins(DockSettings settings)
    {
        PluginList.Children.Clear();
        var found = Plugins.Loaded;
        if (found.Count == 0)
        {
            PluginList.Children.Add(new TextBlock { Text = UiText.Get("PluginsNone"), TextWrapping = TextWrapping.Wrap, Opacity = .7, Margin = new Thickness(0, 6, 0, 0) });
            return;
        }
        foreach (var plugin in found) PluginList.Children.Add(PluginRow(plugin, settings));
    }

    private FrameworkElement PluginRow(PluginInfo plugin, DockSettings settings)
    {
        var box = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var manifest = plugin.Manifest;
        if (manifest is null)
        {
            box.Children.Add(new TextBlock { Text = plugin.Folder, FontWeight = FontWeights.SemiBold });
            box.Children.Add(new TextBlock { Text = UiText.Get("PluginProblem_" + plugin.Problem), TextWrapping = TextWrapping.Wrap, Opacity = .8, Foreground = (System.Windows.Media.Brush)FindResource("DangerText") });
            return box;
        }
        var enabled = Plugins.IsEnabled(manifest, settings.EnabledPlugins);
        var head = string.Join("  ·  ", new[] { manifest.Name, manifest.Version, manifest.Author }.Where(text => text.Length > 0));
        var button = new Button { Content = UiText.Get(enabled ? "PluginDisable" : "PluginEnable"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        button.SetResourceReference(StyleProperty, "SettingsButton");
        AutomationProperties.SetName(button, UiText.Get(enabled ? "PluginDisable" : "PluginEnable") + ": " + manifest.Name);
        button.Click += (_, _) => TogglePlugin(manifest, enabled);
        box.Children.Add(new TextBlock { Text = head, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        if (manifest.Description.Length > 0) box.Children.Add(new TextBlock { Text = manifest.Description, TextWrapping = TextWrapping.Wrap, Opacity = .8 });
        box.Children.Add(new TextBlock { Text = Describe(manifest), TextWrapping = TextWrapping.Wrap, Opacity = .7, FontSize = 11.5 });
        box.Children.Add(button);
        return box;
    }

    /// <summary>What a plugin brings, in words, including every web site it can open.</summary>
    internal static string Describe(PluginManifest manifest)
    {
        var parts = new List<string>();
        if (manifest.Search.Count > 0) parts.Add(UiText.Format("PluginHasSearch", manifest.Search.Count));
        if (manifest.Panel is { } panel) parts.Add(UiText.Format("PluginHasPanel", panel.Actions.Count));
        if (manifest.Hosts.Count > 0) parts.Add(UiText.Format("PluginCanOpen", string.Join(", ", manifest.Hosts)));
        return parts.Count == 0 ? UiText.Get("PluginEmpty") : string.Join(". ", parts) + ".";
    }

    private void TogglePlugin(PluginManifest manifest, bool enabled)
    {
        if (!enabled)
        {
            SavePlugins(Plugins.Disable(_preferences.Current.EnabledPlugins, manifest.Id));
            return;
        }
        // The warning is the point: a plugin is written by someone else. Choosing "No" (the default button) changes nothing.
        var text = UiText.Get("PluginWarning") + "\n\n" + manifest.Name + "\n" + Describe(manifest);
        if (MessageBox.Show(this, text, UiText.Get("PluginEnable") + ": " + manifest.Name, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        SavePlugins(Plugins.Enable(_preferences.Current.EnabledPlugins, manifest));
    }

    private void SavePlugins(IReadOnlyList<PluginApproval>? next)
    {
        if (_preferences.Save(_preferences.Current with { EnabledPlugins = next }) is { } error) { ShowResult(UiText.LocalizeError(error), error: true); return; }
        _applied = _applied with { EnabledPlugins = _preferences.Current.EnabledPlugins };
        ShowPlugins(_preferences.Current);
        UpdateApplyState();
    }

    private void PluginsRefresh_Click(object sender, RoutedEventArgs e)
    {
        Plugins.Refresh();
        ShowPlugins(_preferences.Current);
    }

    private void PluginsFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Plugins.Folder);
            Process.Start(new ProcessStartInfo(Plugins.Folder) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            ShowResult(UiText.Get("PluginsFolderFailed"), error: true);
        }
    }
}
