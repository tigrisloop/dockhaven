using System.Globalization;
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

/// <summary>What the sheet lists, how it is searched, its place in Settings and what a backup may switch on.</summary>
[Collection("UiText")]
public class ShortcutSheetTests
{
    private const uint Ctrl = 2, Alt = 1;
    private static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;

    [Fact]
    public void DockhavensRowsAreTheTableAsItIsNow()
    {
        var before = ShortcutSheetWindow.OwnRows(new DockSettings(), fullDock: true, []);
        Assert.Contains(before, row => row.Keys == "Alt+Shift+Space" && row.Label == ShortcutActions.ById("quicksearch")!.Title());
        Assert.DoesNotContain(before, row => row.Label == ShortcutActions.ById("lock")!.Title()); // it has no keys
        Assert.DoesNotContain(before, row => row.Label == ShortcutActions.ById("quiet")!.Title()); // switched off

        var recorded = ShortcutActions.Assign(new DockSettings(), "lock", new KeyChord(Ctrl | Alt, 0x78 /* F9 */));
        Assert.Contains(ShortcutSheetWindow.OwnRows(recorded, true, []), row => row.Keys == "Ctrl+Alt+F9");
    }

    [Fact]
    public void KeysThatDoNotWorkAreLeftOut()
    {
        var settings = new DockSettings { Mars = new MarsSettings { Provider = "openai" } };
        var rows = ShortcutSheetWindow.OwnRows(settings, true, ["quicksearch"]);
        Assert.DoesNotContain(rows, row => row.Keys == "Alt+Shift+Space"); // Windows would not give them
        Assert.DoesNotContain(rows, row => row.Keys == "Ctrl+Alt+C"); // a key of the Mars box only
        Assert.DoesNotContain(ShortcutSheetWindow.OwnRows(settings, fullDock: false, []), row => row.Keys == "Alt+Shift+D");
    }

    [Fact]
    public void TheSheetsOwnShortcutWorksOnlyWhileTheSheetIsOn()
    {
        var settings = ShortcutActions.Assign(new DockSettings(), "shortcutsheet", new KeyChord(Ctrl | Alt, 0x79));
        Assert.DoesNotContain(ShortcutSheetWindow.OwnRows(settings, true, []), row => row.Keys == "Ctrl+Alt+F10");
        Assert.Contains(ShortcutSheetWindow.OwnRows(settings with { ShortcutSheet = new(true) }, true, []), row => row.Keys == "Ctrl+Alt+F10");
    }

    [Fact]
    public void SearchLooksAtNamesMenusAndKeys()
    {
        SheetRow[] rows = [new("Save As…", "Ctrl+Shift+S", "File"), new("Paste", "Ctrl+V", "Edit"), new("Ölçü", "F9")];
        string[] Found(string query) => [.. ShortcutSheetWindow.Filter(rows, query, Compare).Select(row => row.Label)];
        Assert.Equal(3, Found("  ").Length);
        Assert.Equal(["Save As…"], Found("file save"));
        Assert.Equal(["Paste"], Found("ctrl+v"));
        Assert.Equal(["Ölçü"], Found("olcu"));
        Assert.Empty(Found("print"));
    }

    [Fact]
    public void OnlyMenuCommandsWithAShortcutAreListed_AndTheReasonIsSaidWhenThereAreNone()
    {
        static AppCommand Command(string label, string shortcut) => new(label, "File", shortcut, () => true);
        (IReadOnlyList<SheetRow> Rows, string? Note) Read(params AppCommand[] commands) =>
            ShortcutSheetWindow.ReadApp(1, default, _ => false, (_, _) => commands);

        var (rows, note) = Read(Command("Open", "Ctrl+O"), Command("Exit", ""), Command("Open", "Ctrl+O"));
        Assert.Equal([new SheetRow("Open", "Ctrl+O", "File")], rows);
        Assert.Null(note);
        Assert.Equal("ShortcutSheetNoMenu", Read().Note);
        Assert.Equal("ShortcutSheetNoKeys", Read(Command("Exit", "")).Note);
        Assert.Equal("ShortcutSheetNoMenu", ShortcutSheetWindow.ReadApp(0, default).Note); // the desktop
        Assert.Equal("MenuSearchElevated", ShortcutSheetWindow.ReadApp(1, default, _ => true, (_, _) => []).Note);
    }

    [Theory]
    [InlineData("""{"enabled":{"Shortcut Guide":true}}""", true, true)]
    [InlineData("""{"enabled":{"Shortcut Guide":true}}""", false, false)] // PowerToys is closed
    [InlineData("""{"enabled":{"Shortcut Guide":false}}""", true, false)]
    [InlineData("not json", true, false)]
    public void PowerToysShortcutGuideIsNoticed(string file, bool running, bool expected)
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-guide-");
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "settings.json"), file);
            Assert.Equal(expected, PowerToys.ShortcutGuide(folder.FullName, () => running));
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void ABackupNeverSwitchesTheSheetOn()
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-sheet-backup-");
        try
        {
            var there = Directory.CreateDirectory(Path.Combine(folder.FullName, "there")).FullName;
            var here = Directory.CreateDirectory(Path.Combine(folder.FullName, "here")).FullName;
            File.WriteAllText(Path.Combine(there, "feature-settings.json"), """{ "ShortcutSheet": { "Enabled": true, "Key": "win", "HoldMs": 600 } }""");
            var backup = Path.Combine(folder.FullName, "backup.dockhaven");
            SettingsBackup.Export(there, backup);
            SettingsBackup.Import(here, backup);
            Assert.DoesNotContain("\"Enabled\": true", File.ReadAllText(Path.Combine(here, "feature-settings.json")));
        }
        finally { folder.Delete(true); }
    }

    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public void ThePlaceInSettingsSwitchesItOn_AndOffersAnotherKeyBesidePowerToys() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var language = UiText.Current.Language;
        UiText.Current.SetLanguage(AppLanguage.English);
        var folder = Directory.CreateTempSubdirectory("dockhaven-sheet-settings-");
        try
        {
            var preferences = new ApplicationPreferences(new DockSettingsStore(Path.Combine(folder.FullName, "settings.json")));
            var window = (SettingsWindow)RuntimeHelpers.GetUninitializedObject(typeof(SettingsWindow));
            typeof(SettingsWindow).GetField("_preferences", Hidden)!.SetValue(window, preferences);
            typeof(SettingsWindow).GetField("_featureRefreshes", Hidden)!.SetValue(window, new List<Action>());
            typeof(SettingsWindow).GetField("_shortcutGuideOn", Hidden)!.SetValue(window, (Func<bool>)(() => true));
            var panel = new StackPanel();
            typeof(SettingsWindow).GetMethod("BuildShortcutSheetPanel", Hidden)!.Invoke(window, [panel]);

            var controls = panel.Children.OfType<Border>().Select(row => ((DockPanel)row.Child).Children[0]).ToList();
            var on = (CheckBox)controls[0];
            var key = (ComboBox)controls[1];
            var time = (ComboBox)controls[2];
            Assert.All(controls, control => Assert.NotEqual("", AutomationProperties.GetName(control)));
            var warning = panel.Children.OfType<TextBlock>().Last();
            Assert.Equal(Visibility.Visible, warning.Visibility); // the Windows key and Shortcut Guide

            Assert.False(on.IsChecked);
            on.IsChecked = true;
            key.SelectedIndex = 1;
            time.SelectedIndex = 0;
            Assert.Equal(new ShortcutSheetSettings(true, "rctrl", 400), preferences.Current.ShortcutSheet);
            Assert.Equal(Visibility.Collapsed, warning.Visibility);
        }
        finally
        {
            UiText.Current.SetLanguage(language);
            folder.Delete(true);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    /// <summary>The sheet is built but not shown. Set DOCKHAVEN_SHEET_PNG to a file prefix to see it in three languages.</summary>
    [Fact]
    public void TheSheetShowsBothLists_TheReasonWithoutOne_AndFiltersByTheBox() => Sta.Run(() =>
    {
        var app = TestApplication.Ensure();
        var palette = new ResourceDictionary { Source = new Uri("pack://application:,,,/Dockhaven;component/Design/Palettes/Dark.xaml") };
        app.Resources.MergedDictionaries.Add(palette);
        var language = UiText.Current.Language;
        UiText.Current.SetLanguage(AppLanguage.English);
        var window = new ShortcutSheetWindow();
        try
        {
            SheetRow[] apps = [new("New", "Ctrl+N", "File"), new("Save as…", "Ctrl+Shift+S", "File"), new("Find", "Ctrl+F", "Edit")];
            var own = ShortcutSheetWindow.OwnRows(new DockSettings(), true, []);
            var columns = (Grid)typeof(ShortcutSheetWindow).GetField("_columns", Hidden)!.GetValue(window)!;
            var box = (TextBox)typeof(ShortcutSheetWindow).GetField("_box", Hidden)!.GetValue(window)!;
            List<string> Texts() => [.. Walk(columns).OfType<TextBlock>().Select(t => t.Text)];

            window.Show(apps, null, own);
            Assert.Equal(2, columns.ColumnDefinitions.Count);
            Assert.Contains("Ctrl+Shift+S", Texts());
            Assert.Contains(ShortcutActions.ById("quicksearch")!.Default!.Value.Display, Texts());
            Render(window, "both");

            window.Show([], "ShortcutSheetNoMenu", own);
            Assert.Single(columns.ColumnDefinitions);
            Assert.Contains(UiText.Get("ShortcutSheetNoMenu"), Texts());
            Assert.DoesNotContain(UiText.Get("ShortcutSheetApp"), Texts());
            Render(window, "nomenu");

            window.Show(apps, null, own);
            box.Text = "save";
            Assert.Contains("Ctrl+Shift+S", Texts());
            Assert.DoesNotContain("Ctrl+F", Texts());
            Assert.DoesNotContain(ShortcutActions.ById("quicksearch")!.Default!.Value.Display, Texts());
            box.Text = "nothing like this";
            Assert.Contains(UiText.Get("ShortcutSheetNoMatch"), Texts());

            // Without a menu the empty result is the search's, not the app's; while the menu is still read it is not known.
            window.Show([], "ShortcutSheetNoMenu", own);
            Assert.Contains(UiText.Get("ShortcutSheetNoMatch"), Texts());
            Assert.DoesNotContain(UiText.Get("ShortcutSheetNoMenu"), Texts());
            window.Show([], "MenuSearchReading", own);
            Assert.Contains(UiText.Get("MenuSearchReading"), Texts());
            Assert.DoesNotContain(UiText.Get("ShortcutSheetNoMatch"), Texts());
            box.Text = "";
        }
        finally
        {
            window.Close();
            app.Resources.MergedDictionaries.Remove(palette);
            UiText.Current.SetLanguage(language);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    [Fact]
    public void AScreenReaderHearsTheReason_AndTheFirstMatchAfterAPauseInTyping() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var language = UiText.Current.Language;
        UiText.Current.SetLanguage(AppLanguage.English);
        var window = new ShortcutSheetWindow();
        try
        {
            T Field<T>(string name) => (T)typeof(ShortcutSheetWindow).GetField(name, Hidden)!.GetValue(window)!;
            var box = Field<TextBox>("_box");
            var status = Field<TextBlock>("_status");
            SheetRow[] apps = [new("New", "Ctrl+N", "File"), new("Save as…", "Ctrl+Shift+S", "File")];
            SheetRow[] own = [new("Quick Search", "Alt+Shift+Space")];

            window.Show([], "ShortcutSheetNoMenu", own);
            Assert.Equal(UiText.Get("ShortcutSheetNoMenu"), status.Text);
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(status));
            window.Show(apps, null, own); // the block stays while the lists are made anew
            Assert.Contains(status, Walk(window));
            Assert.DoesNotContain(status, Walk(Field<Grid>("_columns")));

            box.Text = "sav";
            box.Text = "save";
            Assert.Equal("", status.Text); // not at every letter
            PumpUntil(() => status.Text.Length > 0);
            Assert.Equal("Save as…, Ctrl+Shift+S", status.Text);
            box.Text = "quick";
            PumpUntil(() => status.Text.Length > 0);
            Assert.Equal("Quick Search, Alt+Shift+Space", status.Text);
            box.Text = "nothing like this";
            PumpUntil(() => status.Text.Length > 0);
            Assert.Equal(UiText.Get("ShortcutSheetNoMatch"), status.Text);
        }
        finally
        {
            window.Close();
            UiText.Current.SetLanguage(language);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    [Fact]
    public void WhileAnOverlayIsOpenNoHoldCounts_SoItsReleaseStaysWindows() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var open = typeof(OverlayWindow).GetField("_open", BindingFlags.Static | BindingFlags.NonPublic)!;
        var before = open.GetValue(null);
        var overlay = new ShortcutSheetWindow(); // any overlay; it is not shown
        try
        {
            open.SetValue(null, overlay);
            Assert.True(App.ShortcutSheetBlocked());
        }
        finally
        {
            open.SetValue(null, before);
            overlay.Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    /// <summary>This test thread's own dispatcher, for at most five seconds.</summary>
    private static void PumpUntil(Func<bool> done)
    {
        var frame = new DispatcherFrame();
        var until = Environment.TickCount64 + 5000;
        var look = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        look.Tick += (_, _) => frame.Continue = !done() && Environment.TickCount64 < until;
        look.Start();
        Dispatcher.PushFrame(frame);
        look.Stop();
    }

    /// <summary>The window is made as for a real opening (no app in front) but never shown.</summary>
    [Fact]
    public void AnOpenSheetFollowsARecordedShortcut() => Sta.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var preferences = TestApplication.Ensure().FeaturePreferences;
        var before = preferences.Current;
        var window = (ShortcutSheetWindow)typeof(ShortcutSheetWindow).GetMethod("Create", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [(nint?)0])!;
        try
        {
            var columns = (Grid)typeof(ShortcutSheetWindow).GetField("_columns", Hidden)!.GetValue(window)!;
            bool Lists(string keys) => Walk(columns).OfType<TextBlock>().Any(text => text.Text == keys);
            var chord = new KeyChord(Ctrl | Alt, 0x7A /* F11 */);
            Assert.False(Lists(chord.Display));
            Assert.Null(preferences.Save(ShortcutActions.Assign(preferences.Current, "lock", chord)));
            Assert.True(Lists(chord.Display));
        }
        finally
        {
            window.Close();
            preferences.Save(before);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    private static IEnumerable<DependencyObject> Walk(DependencyObject root) =>
        LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(Walk).Prepend(root);

    private static void Render(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("DOCKHAVEN_SHEET_PNG") is not { Length: > 0 } path) return;
        var content = (FrameworkElement)window.Content;
        content.Opacity = 1;
        content.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty, new FontFamily("Segoe UI"));
        var size = new Size(1280, 800);
        content.Measure(size);
        content.Arrange(new Rect(size));
        content.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create($"{path}-{name}.png");
        encoder.Save(file);
    }
}
