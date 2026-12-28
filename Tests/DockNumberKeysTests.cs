using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Win+1 to Win+9 on a made-up keyboard and dock: nothing real is hooked, sent or opened.</summary>
[Collection("UiText")]
public class DockNumberKeysTests
{
    // ----- when the keys are ours -----

    [Fact]
    public void TheKeysAreWantedOnlyWhileSwitchedOnAndTheDockReplacesTheTaskbar()
    {
        Assert.False(new NumberKeysSettings().Enabled); // off until asked for, also for a file from before 1.2.1
        Assert.False(DockNumberKeys.Wanted(null, replacingTaskbar: true));
        Assert.False(DockNumberKeys.Wanted(new(), replacingTaskbar: true));
        Assert.False(DockNumberKeys.Wanted(new(true), replacingTaskbar: false)); // the taskbar is kept: Win+number stays Windows'
        Assert.True(DockNumberKeys.Wanted(new(true), replacingTaskbar: true));
    }

    [Fact]
    public void ABackupNeverSwitchesTheKeysOn()
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-numberkeys-backup-");
        try
        {
            var there = Directory.CreateDirectory(Path.Combine(folder.FullName, "there")).FullName;
            var here = Directory.CreateDirectory(Path.Combine(folder.FullName, "here")).FullName;
            File.WriteAllText(Path.Combine(there, "feature-settings.json"), """{ "NumberKeys": { "Enabled": true } }""");
            var backup = Path.Combine(folder.FullName, "backup.dockhaven");
            SettingsBackup.Export(there, backup);
            SettingsBackup.Import(here, backup);
            Assert.DoesNotContain("\"Enabled\": true", File.ReadAllText(Path.Combine(here, "feature-settings.json")));
        }
        finally { folder.Delete(true); }
    }

    [Theory]
    [InlineData(@"C:\a\app.exe", false, false)]
    [InlineData(@"C:\a\app.exe", true, false)] // a pinned program
    [InlineData("shell:AppsFolder\\Some.App", true, false)]
    [InlineData(@"C:\Users\Public\Documents", true, true)] // a folder
    [InlineData("https://example.com/", true, true)]
    [InlineData("dockhaven-group:g1", true, true)]
    [InlineData("dockhaven-workspace:w1", true, true)]
    public void GroupsFoldersPagesAndWorkspacesOnlyOpen(string target, bool custom, bool onlyOpens) =>
        Assert.Equal(onlyOpens, DockNumberKeys.OnlyOpens(App(target, custom)));

    [Fact]
    public void ThePlaceInSettingsSwitchesItOn() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var language = UiText.Current.Language;
        UiText.Current.SetLanguage(AppLanguage.English);
        var folder = Directory.CreateTempSubdirectory("dockhaven-numberkeys-settings-");
        try
        {
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var preferences = new ApplicationPreferences(new DockSettingsStore(Path.Combine(folder.FullName, "settings.json")));
            var window = (SettingsWindow)RuntimeHelpers.GetUninitializedObject(typeof(SettingsWindow));
            typeof(SettingsWindow).GetField("_preferences", hidden)!.SetValue(window, preferences);
            typeof(SettingsWindow).GetField("_featureRefreshes", hidden)!.SetValue(window, new List<Action>());
            var panel = new StackPanel();
            typeof(SettingsWindow).GetMethod("BuildNumberKeysPanel", hidden)!.Invoke(window, [panel]);

            var on = (CheckBox)((DockPanel)panel.Children.OfType<Border>().Single().Child).Children[0];
            Assert.NotEqual("", AutomationProperties.GetName(on));
            Assert.NotEqual("", AutomationProperties.GetHelpText(on));
            Assert.False(on.IsChecked);
            on.IsChecked = true;
            Assert.Equal(new NumberKeysSettings(true), preferences.Current.NumberKeys);
            on.IsChecked = false;
            Assert.Equal(new NumberKeysSettings(false), preferences.Current.NumberKeys);
            Render(panel);
        }
        finally
        {
            UiText.Current.SetLanguage(language);
            folder.Delete(true);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    /// <summary>Set DOCKHAVEN_NUMBERKEYS_PNG to a file to see the place in Settings.</summary>
    private static void Render(FrameworkElement panel)
    {
        if (Environment.GetEnvironmentVariable("DOCKHAVEN_NUMBERKEYS_PNG") is not { Length: > 0 } path) return;
        // The place as SettingsWindow shows it: its styles, on the window's background, at the width of the pane.
        var resources = new ResourceDictionary();
        foreach (var source in new[] { "Design/Palettes/Dark.xaml", "Design/SettingsControls.xaml" })
            resources.MergedDictionaries.Add(new() { Source = new Uri("pack://application:,,,/Dockhaven;component/" + source) });
        var page = new Border { Resources = resources, Padding = new Thickness(20), Child = panel, Width = 640, FlowDirection = UiText.Current.FlowDirection };
        page.SetResourceReference(Border.BackgroundProperty, "MenuMaterial");
        page.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty, new FontFamily("Segoe UI"));
        page.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextPrimary");
        var frame = new Grid { Children = { page } }; // a right-to-left element is mirrored by its parent
        frame.Measure(new Size(640, 400));
        frame.Arrange(new Rect(0, 0, 640, frame.DesiredSize.Height));
        frame.UpdateLayout();
        var bitmap = new RenderTargetBitmap(640, (int)Math.Ceiling(frame.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    // ----- the key map -----

    private const uint Extended = 1;

    private static NumberKey? Map(uint vk, uint scan, uint flags = 0, bool windows = true, bool shift = false, bool ctrlOrAlt = false, int places = 9) =>
        DockNumberKeys.Map(new HookKey(0x100, vk, scan, flags, 0), windows, shift, ctrlOrAlt, places);

    [Theory]
    [InlineData(0x31, 0x02, 1)]
    [InlineData(0x32, 0x03, 2)]
    [InlineData(0x35, 0x06, 5)]
    [InlineData(0x39, 0x0A, 9)]
    public void TheDigitRowNamesAPlace(uint vk, uint scan, int number) => Assert.Equal(new NumberKey(number, false), Map(vk, scan));

    [Fact]
    public void ShiftAsksForANewWindow() => Assert.Equal(new NumberKey(3, true), Map(0x33, 0x04, shift: true));

    [Theory]
    [InlineData(0xDE, 0x02, 1)] // a digit row that types its digits with Shift: the key types something else
    [InlineData(0xBD, 0x07, 6)]
    public void TheKeysPositionCountsNotItsCharacter(uint vk, uint scan, int number) => Assert.Equal(number, Map(vk, scan)!.Value.Number);

    [Theory]
    [InlineData(0x30, 0x0B, 0u)] // 0
    [InlineData(0x41, 0x1E, 0u)] // a letter
    [InlineData(0x31, 0x00, 0u)] // sent by a program without a position
    [InlineData(0x61, 0x4F, 0u)] // number pad 1
    [InlineData(0x23, 0x4F, 0u)] // number pad 1 with Num Lock off
    [InlineData(0x23, 0x4F, Extended)] // End
    [InlineData(0x69, 0x49, 0u)] // number pad 9
    [InlineData(0x31, 0x02, Extended)]
    public void NoOtherKeyNamesAPlace(uint vk, uint scan, uint flags) => Assert.Null(Map(vk, scan, flags));

    [Fact]
    public void WithoutTheWindowsKeyOrWithCtrlOrAltTheKeyIsNotOurs()
    {
        Assert.Null(Map(0x31, 0x02, windows: false));
        Assert.Null(Map(0x31, 0x02, ctrlOrAlt: true)); // Win+Ctrl+1, Win+Alt+1 and AltGr stay Windows'
    }

    [Fact]
    public void APlaceWhereNothingStandsIsLeftAlone()
    {
        Assert.NotNull(Map(0x33, 0x04, places: 3));
        Assert.Null(Map(0x34, 0x05, places: 3));
        Assert.Null(Map(0x31, 0x02, places: 0));
    }

    // ----- which dock item has which number -----

    private sealed record Tile(DockApp? App);

    private static DockApp App(string target, bool custom = false) => new(target, target) { IsCustomShortcut = custom };

    [Fact]
    public void SeparatorsSpacersSystemButtonsAndRecentAppsHaveNoNumber()
    {
        var one = App(@"C:\a\one.exe");
        var group = App(Groups.TargetFor("g1"), custom: true);
        var recent = App(@"C:\a\recent.exe");
        var running = App(@"C:\a\running.exe");
        // Start button, an app, a separator, a group, a spacer, a running app, a recent app, the Recycle Bin.
        DockApp?[] row = [null, one, App(DockLayoutKit.NewTarget(separator: true)), group, App(DockLayoutKit.NewTarget(separator: false)), running, recent, null];

        var buttons = row.Select(app => new Tile(app)).ToList(); // as on the dock: a button for each
        var found = Enumerable.Range(1, 9).Select(n => DockNumberKeys.Place(buttons, button => button.App, [recent], n)?.App).ToList();

        Assert.Equal([one, group, running], found.Take(3));
        Assert.All(found.Skip(3), Assert.Null); // fewer than nine things on the dock
        Assert.Equal(3, DockNumberKeys.Count([one, App(DockLayoutKit.NewTarget(separator: true)), group, App(DockLayoutKit.NewTarget(separator: false)), running]));
    }

    [Fact]
    public void RightToLeft_NumberOneIsTheRightmostItemOfAMirroredDock() => Sta.Run(() =>
    {
        DockApp[] apps = [App("a.exe"), App("b.exe"), App("c.exe")];
        double[] Positions(System.Windows.FlowDirection direction)
        {
            var row = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, FlowDirection = direction };
            foreach (var app in apps) row.Children.Add(new System.Windows.Controls.Button { Width = 40, Height = 40, DataContext = app });
            var window = new System.Windows.Controls.Grid { Width = 400, Height = 60, Children = { row } };
            window.Measure(new System.Windows.Size(400, 60));
            window.Arrange(new System.Windows.Rect(0, 0, 400, 60));
            var buttons = row.Children.OfType<System.Windows.Controls.Button>().ToList();
            return [.. Enumerable.Range(1, 3).Select(n => DockNumberKeys.Place(buttons, button => button.DataContext as DockApp, [], n)!
                .TransformToAncestor(window).Transform(new System.Windows.Point(20, 0)).X)];
        }

        var mirrored = Positions(System.Windows.FlowDirection.RightToLeft);
        Assert.True(mirrored[0] > mirrored[1] && mirrored[1] > mirrored[2], string.Join(" ", mirrored));
        var plain = Positions(System.Windows.FlowDirection.LeftToRight);
        Assert.True(plain[0] < plain[1] && plain[1] < plain[2], string.Join(" ", plain));
    });

    // ----- the hook user -----

    private const uint Win = WindowsStartKey.Left, RightWin = WindowsStartKey.Right, ShiftKey = 0xA0, CtrlKey = 0xA2;

    private sealed class World : IDisposable
    {
        internal readonly FakeHooks System = new();
        internal readonly HashSet<int> Down = [];
        internal readonly List<uint> Sent = [];
        internal readonly List<NumberKey> Pressed = [];
        internal bool Blocked, SendFails;
        internal readonly DockNumberKeys Keys;

        internal World(int places = 9, bool on = true)
        {
            Keys = new(System.Host, key => Down.Contains(key), input =>
            {
                Sent.AddRange(input.Select(i => (uint)i.Data.Keyboard.VirtualKey));
                return SendFails ? 0u : (uint)input.Length;
            }, () => Blocked, Pressed.Add) { Places = places };
            Keys.Listen(on);
        }

        /// <summary>True when the press was kept from Windows. As in Windows, a kept key never counts as down.</summary>
        internal bool Press(uint vk, uint scan = 0, uint flags = 0)
        {
            var kept = System.Key(vk, scan: scan, flags: flags);
            if (!kept) Down.Add((int)Generic(vk));
            if (!kept) Down.Add((int)vk);
            return kept;
        }

        internal bool Release(uint vk, uint scan = 0)
        {
            var kept = System.Key(vk, up: true, scan: scan);
            Down.Remove((int)vk);
            Down.Remove((int)Generic(vk));
            return kept;
        }

        // Windows answers for "Shift" and "Ctrl" when either of the two is down.
        private static uint Generic(uint vk) => vk switch { 0xA0 or 0xA1 => 0x10, 0xA2 or 0xA3 => 0x11, 0xA4 or 0xA5 => 0x12, _ => vk };

        public void Dispose()
        {
            Keys.Dispose();
            System.Dispose();
        }
    }

    private static uint Digit(int number) => (uint)('0' + number);
    private static uint Scan(int number) => (uint)number + 1;

    [Fact]
    public void WhileOffThereIsNoHook_AndSwitchingOffRemovesIt()
    {
        using var world = new World(on: false);
        Assert.Equal(0, world.System.Installs);
        world.Keys.Listen(true);
        world.Keys.Listen(true);
        Assert.True(world.System.Has(FakeHooks.Keyboard));
        Assert.Equal(1, world.System.Installs);
        world.Keys.Listen(false);
        Assert.False(world.System.Has(FakeHooks.Keyboard));
    }

    [Theory]
    [InlineData(Win)]
    [InlineData(RightWin)]
    public void ThePressAndItsReleaseAreKept_TheWindowsKeyIsNot(uint windows)
    {
        using var world = new World();
        Assert.False(world.Press(windows));
        Assert.True(world.Press(Digit(2), Scan(2)));
        Assert.Equal([new NumberKey(2, false)], world.Pressed);
        Assert.Equal([0xE8u, 0xE8u], world.Sent); // the mask key: Windows sees no lone tap of its key, so no Start
        Assert.True(world.Release(Digit(2), Scan(2)));
        Assert.False(world.Release(windows));
    }

    [Fact]
    public void WithShiftItAsksForANewWindow()
    {
        using var world = new World();
        world.Press(Win);
        world.Press(ShiftKey);
        Assert.True(world.Press(Digit(1), Scan(1)));
        Assert.Equal([new NumberKey(1, true)], world.Pressed);
    }

    [Fact]
    public void AHeldDigitOpensOnce_AndItsReleaseIsKeptAfterTheWindowsKey()
    {
        using var world = new World();
        world.Press(Win);
        Assert.True(world.Press(Digit(1), Scan(1)));
        Assert.True(world.Press(Digit(1), Scan(1)));
        Assert.True(world.Press(Digit(1), Scan(1)));
        Assert.False(world.Release(Win));
        Assert.True(world.Press(Digit(1), Scan(1))); // still repeating after the Windows key: it must not start typing
        Assert.True(world.Release(Digit(1), Scan(1)));
        Assert.Single(world.Pressed);
        Assert.False(world.Press(Digit(1), Scan(1))); // and the next press is an ordinary one
    }

    [Fact]
    public void TwoDigitsUnderOneWindowsKeyAreTwoPresses()
    {
        using var world = new World();
        world.Press(Win);
        world.Press(Digit(1), Scan(1));
        world.Press(Digit(2), Scan(2));
        Assert.True(world.Release(Digit(1), Scan(1)));
        Assert.True(world.Release(Digit(2), Scan(2)));
        Assert.Equal([1, 2], world.Pressed.Select(p => p.Number));
    }

    [Fact]
    public void AReleaseThatGotLostDoesNotSilenceTheKey()
    {
        using var world = new World();
        world.Press(Win);
        world.Press(Digit(1), Scan(1)); // its release is lost (a lock, a Windows prompt)
        world.Down.Clear();
        world.Press(Win);
        Assert.True(world.Press(Digit(1), Scan(1)));
        Assert.Equal(2, world.Pressed.Count);
    }

    [Fact]
    public void AKeyThatPassedKeepsPassing()
    {
        using var world = new World(places: 0);
        Assert.False(world.Press(Digit(1), Scan(1))); // typing, or nothing at that place
        world.Press(Win);
        world.Keys.Places = 3;
        Assert.False(world.Press(Digit(1), Scan(1))); // a repeat of a press the app has: its release must reach the app too
        Assert.False(world.Release(Digit(1), Scan(1)));
        Assert.Empty(world.Pressed);
    }

    [Theory]
    [InlineData("nothing there")]
    [InlineData("full screen, locked or display off")]
    [InlineData("Ctrl")]
    [InlineData("no Windows key")]
    public void OtherwiseTheKeyIsLeftAlone(string why)
    {
        using var world = new World(places: why == "nothing there" ? 1 : 9);
        world.Blocked = why.StartsWith("full");
        if (why != "no Windows key") world.Press(Win);
        if (why == "Ctrl") world.Press(CtrlKey);
        Assert.False(world.Press(Digit(2), Scan(2)));
        Assert.False(world.Release(Digit(2), Scan(2)));
        Assert.Empty(world.Pressed);
        Assert.Empty(world.Sent);
    }

    [Fact]
    public void WhenTheMaskCannotBeSentWindowsKeepsTheKey()
    {
        using var world = new World();
        world.SendFails = true;
        world.Press(Win);
        Assert.False(world.Press(Digit(1), Scan(1)));
        Assert.False(world.Release(Digit(1), Scan(1)));
        Assert.Empty(world.Pressed); // one opening only: Windows' own shortcut
    }

    [Fact]
    public void ANumberKeyEndsTheHoldOfTheShortcutSheet()
    {
        using var world = new World();
        var armed = 0;
        var shown = 0;
        var now = 1000L;
        using var sheet = new ShortcutSheetHost(world.System.Host, key => world.Down.Contains(key), input => (uint)input.Length, () => now,
            _ => armed++, () => false, action => action(), _ => shown++, () => { }, () => { });
        sheet.Apply(new ShortcutSheetSettings(true, ShortcutSheetSettings.WindowsKey, 600));

        world.Press(Win);
        Assert.True(world.Press(Digit(1), Scan(1)));
        now += 1000;
        sheet.Elapsed();

        Assert.Equal((1, 0), (armed, shown)); // the hold began, the digit ended it
        Assert.False(sheet.TookWindowsKey);
        Assert.Equal([new NumberKey(1, false)], world.Pressed);
        Assert.True(world.Release(Digit(1), Scan(1)));
        Assert.False(world.Release(Win));
    }

    [Fact]
    public void DockhavensStartDoesNotOpenWhenTheWindowsKeyIsLetGo() => Sta.Run(() =>
    {
        using var world = new World();
        var opened = 0;
        var startSent = 0;
        using var start = new WindowsStartKey(Dispatcher.CurrentDispatcher, () => true, () => opened++, hooks: world.System.Host,
            send: input => { startSent++; return (uint)input.Length; }, isDown: key => world.Down.Contains(key));
        world.Press(Win);
        world.Press(Digit(1), Scan(1));
        world.Release(Digit(1), Scan(1));
        Assert.False(world.Release(Win));
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Assert.Equal((0, 0), (opened, startSent));
        Dispatcher.CurrentDispatcher.InvokeShutdown();
    });
}
