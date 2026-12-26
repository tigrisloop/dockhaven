using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection("UiText")]
public sealed class QuickLookSettingsTests
{
    private static void Set(SettingsWindow window, string field, object value) =>
        typeof(SettingsWindow).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, value);

    [Fact]
    public void TheSwitchIsOffAtFirstAndSaves_AndSettingsSaysWhenPeekHasSpace() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        UiText.Current.SetLanguage(AppLanguage.English);
        var folder = Directory.CreateTempSubdirectory("dockhaven-quicklook-settings-");
        try
        {
            var preferences = new ApplicationPreferences(new DockSettingsStore(Path.Combine(folder.FullName, "settings.json")));
            // Only the panel's builder is run: the whole window cannot load its pictures inside the test host.
            var window = (SettingsWindow)RuntimeHelpers.GetUninitializedObject(typeof(SettingsWindow));
            Set(window, "_preferences", preferences);
            var refreshes = new List<Action>();
            Set(window, "_featureRefreshes", refreshes);
            var peek = false;
            Set(window, "_peekHoldsSpace", new Func<bool>(() => peek));
            var panel = new StackPanel();
            typeof(SettingsWindow).GetMethod("BuildQuickLookPanel", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [panel]);
            var toggle = Assert.Single(ScreenReader.Walk(panel).OfType<CheckBox>());
            var note = panel.Children.OfType<TextBlock>().Last();

            Assert.False(toggle.IsChecked);
            Assert.Null(preferences.Current.QuickLook);
            Assert.Equal(UiText.Get("QuickLookSetting"), AutomationProperties.GetName(toggle));

            Assert.Equal(Visibility.Collapsed, note.Visibility);

            toggle.IsChecked = true;
            Assert.True(preferences.Current.QuickLook!.Enabled);
            toggle.IsChecked = false;
            Assert.False(preferences.Current.QuickLook!.Enabled);

            preferences.Save(preferences.Current with { QuickLook = new(true) }); // changed elsewhere while Settings is open
            peek = true;
            Assert.Single(refreshes)();
            Assert.True(toggle.IsChecked);
            Assert.Equal(Visibility.Visible, note.Visibility);
        }
        finally
        {
            folder.Delete(true);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });
}
