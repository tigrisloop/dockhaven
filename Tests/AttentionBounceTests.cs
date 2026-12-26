using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>A flashing app bounces its dock icon once per request. No real window is flashed and no shell hook is registered.</summary>
public class AttentionBounceTests
{
    private const int Flash = 0x8006, Redraw = 6, Destroyed = 2;

    private nint _foreground = 1;
    private readonly List<nint> _requests = [];
    private readonly List<string> _log = [];
    private readonly List<nint> _registered = [], _removed = [];
    private readonly List<uint> _events = [];
    private readonly List<WindowEvents.Callback> _callbacks = [];
    private bool _refuse;

    private TaskbarFlashWatcher Watcher()
    {
        var events = new WindowEvents((first, _, callback, _) => { _events.Add(first); _callbacks.Add(callback); return 5; },
            _ => _events.Clear(), window => window);
        var watcher = new TaskbarFlashWatcher(() => _foreground, window => window == 101 ? 100 : window, // 101 is a dialog of 100
            window => { if (_refuse) return false; _registered.Add(window); return true; }, _removed.Add, events, _log.Add);
        watcher.Requested += _requests.Add;
        return watcher;
    }

    [Fact]
    public void TheFlashesOfOneRequestBounceOnce()
    {
        var watcher = Watcher();
        for (var i = 0; i < 7; i++) { watcher.Heard(Flash, 100); watcher.Heard(Redraw, 100); }
        watcher.Heard(Flash, 200);
        Assert.Equal([100, 200], _requests);
    }

    [Fact]
    public void ARequestEndsWhenTheWindowComesToTheFrontOrCloses()
    {
        var watcher = Watcher();
        watcher.Heard(Flash, 100);
        watcher.CameToFront(100);
        watcher.Heard(Flash, 100);
        watcher.Heard(Destroyed, 100);
        watcher.Heard(Flash, 100);
        Assert.Equal([100, 100, 100], _requests);
    }

    [Fact]
    public void ADialogOfTheWindowEndsItsRequestToo()
    {
        var watcher = Watcher();
        watcher.Heard(Flash, 100);
        watcher.CameToFront(101);
        watcher.Heard(Flash, 100);
        Assert.Equal([100, 100], _requests);
    }

    [Fact]
    public void AWindowAlreadyInFrontAsksForNothing()
    {
        var watcher = Watcher();
        _foreground = 100;
        watcher.Heard(Flash, 100);
        watcher.Heard(Flash, 0);
        watcher.Heard(Redraw, 200);
        Assert.Empty(_requests);
    }

    [Fact]
    public void ARefusedRegistrationIsLoggedOnceAndTheDockCarriesOn() => Sta.Run(() =>
    {
        _refuse = true;
        var watcher = Watcher();
        Assert.False(watcher.Start());
        Assert.False(watcher.Start());
        Assert.True(watcher.Refused);
        Assert.Single(_log);
        Assert.Empty(_events);
    });

    [Fact]
    public void TheShellsMessagesArriveAndSwitchingOffRemovesEverything() => Sta.Run(() =>
    {
        var watcher = Watcher();
        Assert.True(watcher.Start());
        Assert.True(watcher.Start());
        var window = Assert.Single(_registered);
        Assert.Equal([WindowEvents.Foreground], _events);
        var message = RegisterWindowMessage("SHELLHOOK");

        SendMessage(window, message, Flash, 300);
        SendMessage(window, message, Flash, 300);
        Assert.Equal([300], _requests);
        _callbacks[0](0, WindowEvents.Foreground, 300, 0, 0, 0, 0);
        SendMessage(window, message, Flash, 300);
        Assert.Equal([300, 300], _requests);

        watcher.Stop();
        Assert.Equal([window], _removed);
        Assert.Empty(_events);
        Assert.True(watcher.Start());
        SendMessage(_registered[^1], message, Flash, 300); // a request from before the switch went off is forgotten
        Assert.Equal([300, 300, 300], _requests);
        watcher.Stop();
    });

    private static TrackedWindow Window(string path) => new(1, "w", path);

    [Fact]
    public void ThePinComesFirstThenAGroupThatHoldsTheAppThenTheRunningIcon()
    {
        AppGroup[] groups = [new("0123abcd", "Work", [new AppGroupApp("Mail", @"C:\a\mail.exe")])];
        var group = Groups.TargetFor("0123abcd");
        string[] pins = [group, @"C:\a\chat.exe"], running = [@"C:\a\mail.exe", @"C:\a\other.exe"];

        string? Icon(string path) => TaskbarFlashWatcher.IconFor(Window(path), pins, running, pin => pin, groups);
        Assert.Equal(@"C:\a\chat.exe", Icon(@"C:\a\CHAT.exe"));
        Assert.Equal(group, Icon(@"C:\a\mail.exe"));
        Assert.Equal(@"C:\a\other.exe", Icon(@"C:\a\other.exe"));
        Assert.Null(Icon(@"C:\a\none.exe"));
        Assert.True(TaskbarFlashWatcher.Owns(group, Window(@"C:\a\mail.exe"), groups));
        Assert.False(TaskbarFlashWatcher.Owns(group, Window(@"C:\a\chat.exe"), groups));
    }

    [Fact]
    public void TheSwitchIsOffAtFirstAndSurvivesSaving()
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-bounce-");
        try
        {
            var store = new DockSettingsStore(Path.Combine(folder.FullName, "settings.json"));
            Assert.NotEqual(true, store.Load().Settings.AttentionBounce?.Enabled);
            Assert.Null(store.Save(store.Load().Settings with { AttentionBounce = new() { Enabled = true } }));
            Assert.True(store.Load().Settings.AttentionBounce!.Enabled);
        }
        finally { folder.Delete(true); }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
}

[Collection("UiText")]
public sealed class AttentionBounceSettingsTests
{
    private static void Set(SettingsWindow window, string field, object value) =>
        typeof(SettingsWindow).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, value);

    [Fact]
    public void TheSwitchSavesAndFollowsChangesMadeElsewhere() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        UiText.Current.SetLanguage(AppLanguage.English);
        var folder = Directory.CreateTempSubdirectory("dockhaven-bounce-");
        try
        {
            var preferences = new ApplicationPreferences(new DockSettingsStore(Path.Combine(folder.FullName, "settings.json")));
            // Only the panel's builder is run: the whole window cannot load its pictures inside the test host.
            var window = (SettingsWindow)RuntimeHelpers.GetUninitializedObject(typeof(SettingsWindow));
            Set(window, "_preferences", preferences);
            var refreshes = new List<Action>();
            Set(window, "_featureRefreshes", refreshes);
            var panel = new StackPanel();
            typeof(SettingsWindow).GetMethod("BuildAttentionBouncePanel", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [panel]);
            var toggle = Assert.Single(ScreenReader.Walk(panel).OfType<CheckBox>());

            Assert.False(toggle.IsChecked);
            Assert.Equal(UiText.Get("AttentionBounceSetting"), AutomationProperties.GetName(toggle));
            toggle.IsChecked = true;
            Assert.True(preferences.Current.AttentionBounce!.Enabled);
            toggle.IsChecked = false;
            Assert.False(preferences.Current.AttentionBounce!.Enabled);

            preferences.Save(preferences.Current with { AttentionBounce = new() { Enabled = true } });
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
