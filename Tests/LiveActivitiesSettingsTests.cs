using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection("UiText")]
public sealed class LiveActivitiesSettingsTests
{
    private static void Set(SettingsWindow window, string field, object value) =>
        typeof(SettingsWindow).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, value);

    [Fact]
    public void TheIslandHasItsSwitchAgainOffAtFirstAndSavingWorks() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        UiText.Current.SetLanguage(AppLanguage.English);
        var folder = Directory.CreateTempSubdirectory("dockhaven-island-");
        try
        {
            var preferences = new ApplicationPreferences(new DockSettingsStore(Path.Combine(folder.FullName, "settings.json")));
            // Only the panel's builder is run: the whole window cannot load its pictures inside the test host.
            var window = (SettingsWindow)RuntimeHelpers.GetUninitializedObject(typeof(SettingsWindow));
            Set(window, "_preferences", preferences);
            var refreshes = new List<Action>();
            Set(window, "_featureRefreshes", refreshes);
            var panel = new StackPanel();
            typeof(SettingsWindow).GetMethod("BuildLiveActivitiesPanel", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [panel]);
            var toggles = ScreenReader.Walk(panel).OfType<CheckBox>().ToList();
            Assert.Equal(3, toggles.Count);
            var toggle = toggles[0];
            var (claude, downloads) = (toggles[1], toggles[2]);
            Assert.False(claude.IsChecked);
            Assert.False(downloads.IsChecked);
            claude.IsChecked = true;
            Assert.True(preferences.Current.LiveActivities!.ClaudeCode);
            Assert.False(preferences.Current.LiveActivities.Downloads);
            downloads.IsChecked = true;
            claude.IsChecked = false;
            Assert.False(preferences.Current.LiveActivities!.ClaudeCode);
            Assert.True(preferences.Current.LiveActivities.Downloads);

            Assert.False(toggle.IsChecked);
            Assert.False(preferences.Current.Island);
            Assert.Equal(UiText.Get("IslandSetting"), AutomationProperties.GetName(toggle));

            toggle.IsChecked = true;
            Assert.True(preferences.Current.Island);
            toggle.IsChecked = false;
            Assert.False(preferences.Current.Island);

            preferences.Save(preferences.Current with { Island = true }); // changed elsewhere while Settings is open
            Assert.Single(refreshes)();
            Assert.True(toggle.IsChecked);
        }
        finally
        {
            folder.Delete(true);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });
}
