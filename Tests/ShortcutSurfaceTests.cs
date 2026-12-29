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

/// <summary>What shows or runs a shortcut outside the Settings, Keyboard list: the older switch labels, Start and the compact dock.</summary>
[Collection("UiText")]
public class ShortcutSurfaceTests
{
    private const uint Alt = 1, Ctrl = 2, Shift = 4;

    [Fact]
    public void ASwitchLabelSaysWhoHasItsKeys()
    {
        var settings = ShortcutActions.Assign(new(), "lock", new KeyChord(Alt | Shift, 'Q'));
        Assert.Equal("Alt+Shift+Q", SettingsWindow.SwitchKeys(settings, "quiet")); // switched off, it takes no keys
        Assert.Equal(UiText.Format("HotkeysTakenBy", ShortcutActions.ById("lock")!.Title()),
            SettingsWindow.SwitchKeys(settings with { QuietHotkey = true }, "quiet"));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]  // the Windows key and the Start button follow the choice
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]  // a recorded shortcut is Dockhaven Start's own
    public void ARecordedShortcutOpensDockhavenStart(bool windowsChosen, bool recordedShortcut, bool windowsOpens) =>
        Assert.Equal(windowsOpens, App.OpensWindowsStart(new DockSettings { UseWindowsStart = windowsChosen }, recordedShortcut));

    [Fact]
    public void TheIslandsHelpNamesTheDockKeyboardKeysAsTheyAreNow() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var language = UiText.Current.Language;
        UiText.Current.SetLanguage(AppLanguage.English);
        var folder = Directory.CreateTempSubdirectory("dockhaven-island-keys-");
        try
        {
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var preferences = new ApplicationPreferences(new DockSettingsStore(Path.Combine(folder.FullName, "settings.json")));
            // Only the panel's builder is run: the whole window cannot load its pictures inside the test host.
            var window = (SettingsWindow)RuntimeHelpers.GetUninitializedObject(typeof(SettingsWindow));
            typeof(SettingsWindow).GetField("_preferences", hidden)!.SetValue(window, preferences);
            var refreshes = new List<Action>();
            typeof(SettingsWindow).GetField("_featureRefreshes", hidden)!.SetValue(window, refreshes);
            var panel = new StackPanel();
            typeof(SettingsWindow).GetMethod("BuildLiveActivitiesPanel", hidden)!.Invoke(window, [panel]);
            var help = panel.Children.OfType<TextBlock>().Last();
            Assert.Equal(UiText.Format("LiveActivitiesKeysHelp", "Alt+Shift+D"), help.Text);

            void Record(DockSettings settings)
            {
                Assert.Null(preferences.Save(settings));
                refreshes.ForEach(refresh => refresh());
            }
            Record(ShortcutActions.Assign(preferences.Current, "dockkeys", new KeyChord(Ctrl | Alt, 0x78 /* F9 */)));
            Assert.Equal(UiText.Format("LiveActivitiesKeysHelp", "Ctrl+Alt+F9"), help.Text);

            Record(ShortcutActions.Assign(preferences.Current, "lock", new KeyChord(Ctrl | Alt, 0x78))); // the dock keyboard has no keys left
            Assert.Equal(Visibility.Collapsed, help.Visibility);
        }
        finally
        {
            UiText.Current.SetLanguage(language);
            folder.Delete(true);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    /// <summary>Release review finding 9: without the full dock nothing told the compact dock of a full-screen app.</summary>
    [Fact]
    public void TheCompactDockAsksForItselfWhetherAFullScreenAppIsInFront() => Sta.Run(() =>
    {
        var app = TestApplication.Ensure();
        var real = app.FullScreenAppInFront;
        var dock = new DockWindow(app, new Display(0, "test", new Int32Rect(0, 0, 1920, 1080), true)); // never shown
        try
        {
            app.FullScreenAppInFront = () => false;
            Assert.False(dock.FullScreenInFront);
            app.FullScreenAppInFront = () => true;
            Assert.True(dock.FullScreenInFront);
            app.FullScreenAppInFront = () => false;
            dock.SetFullScreen(true); // the full dock on the main display says so
            Assert.True(dock.FullScreenInFront);
        }
        finally
        {
            app.FullScreenAppInFront = real;
            dock.Close();
        }
    });

    [Fact]
    public void TheCompactDocksAllAppsButtonNamesTheKeysAsTheyAreNow() => Sta.Run(() =>
    {
        var app = TestApplication.Ensure();
        var preferences = app.FeaturePreferences;
        var before = preferences.Current;
        var language = UiText.Current.Language;
        var dock = new DockWindow(app, new Display(0, "test", new Int32Rect(0, 0, 1920, 1080), true)); // never shown
        try
        {
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            // The test host cannot load the dock's pictures, so the dock gets a plain button to stand for All apps.
            var button = new Button { ToolTip = ShortcutActions.Tip("launcher", "HotkeysAllApps", UiText.Get("HotkeysAllAppsPlain"), before) };
            typeof(DockWindow).GetField("_allApps", hidden)!.SetValue(dock, button);
            // The lock takes the app grid's keys, so the button must no longer name them.
            var settings = ShortcutActions.Assign(before, "lock", new KeyChord(Ctrl | Alt, 0x28 /* Down */));
            Assert.Null(preferences.Save(settings));
            var expected = ShortcutActions.Tip("launcher", "HotkeysAllApps", UiText.Get("HotkeysAllAppsPlain"), settings);
            Assert.Equal(expected, button.ToolTip);
            Assert.Equal(expected, AutomationProperties.GetName(button));
        }
        finally
        {
            preferences.Save(before);
            UiText.Current.SetLanguage(language);
            dock.Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });
}
