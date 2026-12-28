using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Widgets;
using static Dockhaven.Tests.QuickSearchHarness;

namespace Dockhaven.Tests;

/// <summary>
/// The shelf under an empty Quick Search box, the four views and dragging a file out. Nothing here touches the real clipboard,
/// starts a real drag, opens anything or writes outside its own temp folder.
/// </summary>
[Collection("UiText")]
public class QuickSearchShelfTests : IDisposable
{
    private const string Notes = @"C:\qzx-test\notes.txt";
    private const string Plan = @"C:\qzx-test\plan.txt";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dh-shelf-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    /// <summary>A window with its own settings, history, clipboard list and launcher.</summary>
    private sealed class Shelf
    {
        public required QuickSearchWindow Window;
        public required QuickSearchHistory History;
        public required ClipboardHistory Clips;
        public QuickSearchShelfSettings Settings = new();
        public bool HistoryOn;
        public readonly List<string> Opened = [];
        public readonly List<string> Copied = [];

        public List<object> Lines => [.. Field<ItemsControl>(Window, "_list").Items.Cast<object>()];
        public List<string> Titles => [.. Lines.Select(line => Get<string>(line, "Title"))];
        public List<string> Details => [.. Lines.Select(line => Get<string>(line, "Detail"))];

        /// <summary>What the window does when it appears and when its box is emptied.</summary>
        public void Refresh() => Call(Window, "Query");
        public void Press(Key key) => Call(Window, "Press", key);
        public bool Shortcut(Key key, Key system, ModifierKeys modifiers, bool repeat = false) =>
            (bool)Call(Window, "Shortcut", key, system, modifiers, repeat)!;
        public bool Alt(Key digit) => Shortcut(Key.System, digit, ModifierKeys.Alt);
        public bool Ctrl(Key digit) => Shortcut(digit, Key.None, ModifierKeys.Control);
        public void Type(string text)
        {
            Box(Window).Text = text;
            Pump(() => Field<string>(Window, "_shownFor") == text && Field<bool>(Window, "_complete"));
        }
        public void Menu(int row, string key)
        {
            var actions = Get<(string Name, Action Run)[]>(Lines[row], "Menu");
            actions.Single(action => action.Name == UiText.Get(key)).Run();
        }
    }

    private static object? Call(object owner, string name, params object[] arguments) =>
        owner.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(owner, arguments);

    private static T Get<T>(object owner, string name) => (T)owner.GetType().GetProperty(name)!.GetValue(owner)!;

    private void Use(Action<Shelf> body) => Run(window =>
    {
        // Opening a row dismisses the window with a fade that needs a shown window: count it as closing already.
        typeof(OverlayWindow).GetField("_dismissing", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, true);
        Shelf shelf = null!;
        uint sequence = 0;
        shelf = new Shelf
        {
            Window = window,
            History = new(() => Path.Combine(_folder, "history.json"), () => shelf.HistoryOn),
            Clips = new(clip => { shelf.Copied.Add(clip.Text); sequence++; }, () => sequence),
        };
        Set(window, "_history", shelf.History);
        Set(window, "_clipboard", shelf.Clips);
        Set(window, "_shelf", (Func<QuickSearchShelfSettings>)(() => shelf.Settings));
        Set(window, "_saveShelf", (Action<QuickSearchShelfSettings>)(changed => shelf.Settings = changed));
        Set(window, "_launch", (Action<string>)shelf.Opened.Add);
        Set(window, "_launchApp", (Action<string>)shelf.Opened.Add);
        Set(window, "_preview", (Action<string>)shelf.Opened.Add);
        Set(window, "_apps", new List<InstalledApp> { new("Qzx Editor", "qzx.editor!App") });
        Set(window, "_files", new List<SearchWidget.Entry> { new("qzx notes.txt", Notes, false), new("qzx link", @"C:\qzx-test\qzx.lnk", true) });
        body(shelf);
    });

    private static QuickSearchShelfSettings Pins(params string[] targets) =>
        new() { Pins = [.. targets.Select(target => new QuickSearchPin(Path.GetFileName(target), target))] };

    private static void Remember(Shelf shelf, params string[] queries)
    {
        shelf.HistoryOn = true;
        foreach (var query in queries) shelf.History.Add(query);
    }

    [Fact]
    public void AnEmptyBoxShowsThePinsWithTheirKeysAndThenTheRecentSearches() => Use(shelf =>
    {
        shelf.Settings = Pins(Notes, Plan);
        Remember(shelf, "one", "two");
        shelf.Refresh();
        Assert.Equal(["notes.txt", "plan.txt", "two", "one", UiText.Get("QuickSearchShelfClear")], shelf.Titles);
        Assert.Equal(["Alt+1", "Alt+2"], shelf.Details.Take(2));
    });

    [Fact]
    public void WithNothingPinnedAndTheHistoryOffAnEmptyBoxShowsNothing() => Use(shelf =>
    {
        shelf.Refresh();
        Assert.Empty(shelf.Titles);
        Assert.False(Directory.Exists(_folder));
    });

    [Fact]
    public void AltAndADigitOpenThatPin() => Use(shelf =>
    {
        var (first, second) = (RealFile("first.txt"), RealFile("second.txt"));
        shelf.Settings = Pins(first, second);
        shelf.Refresh();
        Assert.True(shelf.Alt(Key.D2));
        Assert.Equal([second], shelf.Opened);
        Assert.True(shelf.Alt(Key.D9));                                                        // no ninth pin
        Assert.False(shelf.Shortcut(Key.System, Key.D1, ModifierKeys.Alt | ModifierKeys.Control)); // AltGr types a character
        Assert.False(shelf.Alt(Key.NumPad1));                                                  // Alt and the number pad type codes
        Assert.False(shelf.Alt(Key.F4));
        Assert.True(shelf.Shortcut(Key.System, Key.D1, ModifierKeys.Alt, repeat: true));       // a held key opens once
        Assert.Equal([second], shelf.Opened);
    });

    /// <summary>Windows completes a path without an ending: "probe" runs "probe.bat". A backup could bring such a pin.</summary>
    [Fact]
    public void APinOpensOnlyTheFileOfItsExactNameElseItsFolder() => Use(shelf =>
    {
        RealFile("probe.bat");
        var bare = RealFile("bare");
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "tools")).FullName;
        shelf.Settings = Pins(Path.Combine(_folder, "probe"), Path.Combine(_folder, "gone.txt"), bare, folder);
        shelf.Refresh();
        foreach (var key in new[] { Key.D1, Key.D2, Key.D3, Key.D4 }) shelf.Alt(key);
        var parent = _folder + Path.DirectorySeparatorChar;
        Assert.Equal([parent, parent, parent, folder + Path.DirectorySeparatorChar], shelf.Opened);
    });

    private string RealFile(string name)
    {
        var path = Path.Combine(Directory.CreateDirectory(_folder).FullName, name);
        File.WriteAllText(path, "");
        return path;
    }

    [Fact]
    public void AnAppAndAWindowsPageOpenTheirOwnWay() => Use(shelf =>
    {
        var page = SettingsCatalog.All[0].Target;
        shelf.Settings = new() { Pins = [new("App", InstalledApp.ShellPrefix + "qzx!App"), new("Page", page)] };
        shelf.Refresh();
        shelf.Alt(Key.D1);
        shelf.Alt(Key.D2);
        Assert.Equal([InstalledApp.ShellPrefix + "qzx!App", page], shelf.Opened);
    });

    [Fact]
    public void APinThatMayNotBeLaunchedIsNeitherShownNorOpened() => Use(shelf =>
    {
        shelf.Settings = new() { Pins = [new("Bad", @"C:\qzx-test\bad.cmd")] };
        shelf.Refresh();
        shelf.Alt(Key.D1);
        Assert.Empty(shelf.Titles);
        Assert.Empty(shelf.Opened);
    });

    [Fact]
    public void AltDigitOpensNothingWhileSomethingIsTyped() => Use(shelf =>
    {
        shelf.Settings = Pins(Plan);
        shelf.Type("qzx");
        Assert.True(shelf.Alt(Key.D1));
        Assert.Empty(shelf.Opened);
    });

    [Fact]
    public void CtrlDigitsSwitchTheViewAndTheSameOneGoesBackToEverything() => Use(shelf =>
    {
        shelf.Type("qzx");
        var all = shelf.Titles;
        Assert.Contains("Qzx Editor", all);
        Assert.Contains("qzx notes.txt", all);

        Assert.True(shelf.Ctrl(Key.D1));
        Pump(() => shelf.Titles.SequenceEqual(["Qzx Editor"]));
        shelf.Ctrl(Key.NumPad2);
        Pump(() => shelf.Titles.Contains("qzx notes.txt") && !shelf.Titles.Contains("Qzx Editor") && shelf.Titles.Count == 2);
        shelf.Ctrl(Key.D2);
        Pump(() => shelf.Titles.SequenceEqual(all));

        shelf.Type("right half");
        shelf.Ctrl(Key.D3);
        Pump(() => Field<string>(shelf.Window, "_shownFor") == "right half" && Field<bool>(shelf.Window, "_complete"));
        Assert.NotEmpty(shelf.Lines);
        Assert.All(shelf.Lines, line => Assert.Matches("^(action|window):", Get<string>(line, "Id")));
        Assert.False(shelf.Shortcut(Key.D5, Key.None, ModifierKeys.Control));
    });

    [Fact]
    public void AKeyRightAfterASwitchWaitsForTheNewView() => Use(shelf =>
    {
        shelf.Type("qzx");
        shelf.Ctrl(Key.D2);
        shelf.Press(Key.Enter); // the rows of everything are still on screen: the app is on top there
        Pump(() => shelf.Opened.Count > 0);
        Assert.DoesNotContain("qzx.editor", shelf.Opened[0]);
    });

    [Fact]
    public void TheClipboardViewShowsTheCopiesFilteredAndCopiesOneBack() => Use(shelf =>
    {
        shelf.Clips.Recording = true;
        foreach (var text in new[] { "alpha", "beta", "gamma\nsecond line" }) shelf.Clips.Add(new(text));
        shelf.Ctrl(Key.D4);
        Pump(() => shelf.Titles.SequenceEqual(["gamma second line", "beta", "alpha"]));
        shelf.Type("ph");
        Assert.Equal(["alpha"], shelf.Titles);
        shelf.Press(Key.Enter);
        Assert.Equal(["alpha"], shelf.Copied);
        Assert.Empty(shelf.Opened);
    });

    [Fact]
    public void WithTheWidgetOffTheClipboardViewSaysSo() => Use(shelf =>
    {
        shelf.Clips.Add(new("left from before"));
        shelf.Ctrl(Key.D4);
        Assert.Equal([UiText.Get("QuickSearchShelfClipboardOff")], shelf.Titles);
        shelf.Press(Key.Enter);
        Assert.Empty(shelf.Copied);
    });

    [Fact]
    public void ASearchIsRememberedOnlyWhenAResultWasOpened() => Use(shelf =>
    {
        shelf.HistoryOn = true;
        shelf.Type("qzx");
        shelf.Type("qzx notes");
        Assert.Empty(shelf.History.Recent());
        shelf.Press(Key.Enter);
        Assert.Equal(["qzx notes"], shelf.History.Recent());
    });

    [Fact]
    public void WithTheHistoryOffOpeningAResultWritesNothing() => Use(shelf =>
    {
        shelf.Type("qzx");
        shelf.Press(Key.Enter); // the app is on top
        Assert.Equal([InstalledApp.ShellPrefix + "qzx.editor!App"], shelf.Opened);
        Assert.False(Directory.Exists(_folder));
    });

    [Fact]
    public void WhatIsTypedInTheClipboardViewIsNeverRemembered() => Use(shelf =>
    {
        shelf.HistoryOn = true;
        shelf.Clips.Recording = true;
        shelf.Clips.Add(new("alpha"));
        shelf.Ctrl(Key.D4);
        shelf.Type("alp");
        shelf.Press(Key.Enter);
        Assert.Equal(["alpha"], shelf.Copied);
        Assert.Empty(shelf.History.Recent());
    });

    [Fact]
    public void ARecentSearchComesBackIntoTheBox() => Use(shelf =>
    {
        Remember(shelf, "qzx notes");
        shelf.Refresh();
        shelf.Press(Key.Enter);
        Assert.Equal("qzx notes", Box(shelf.Window).Text);
        Pump(() => shelf.Titles.Contains("qzx notes.txt"));
        Assert.Empty(shelf.Opened);
    });

    [Fact]
    public void DeleteOnAnEmptyBoxClearsTheRecentSearches() => Use(shelf =>
    {
        shelf.Settings = Pins(Plan);
        Remember(shelf, "one");
        shelf.Refresh();
        Assert.False(shelf.Shortcut(Key.Delete, Key.None, ModifierKeys.Control));
        Assert.False(shelf.Shortcut(Key.Delete, Key.None, ModifierKeys.None, repeat: true)); // held while emptying the box
        Box(shelf.Window).Text = "x";
        Assert.False(shelf.Shortcut(Key.Delete, Key.None, ModifierKeys.None));
        Box(shelf.Window).Text = "";
        Assert.Equal(["one"], shelf.History.Recent());
        shelf.Refresh();
        Assert.True(shelf.Shortcut(Key.Delete, Key.None, ModifierKeys.None));
        Assert.Empty(shelf.History.Recent());
        Assert.Equal(["plan.txt"], shelf.Titles);
    });

    [Fact]
    public void AppsAndFilesArePinnedFromTheirMenusAndUnpinnedFromTheShelf() => Use(shelf =>
    {
        shelf.Type("qzx");
        shelf.Menu(shelf.Titles.IndexOf("Qzx Editor"), "QuickSearchShelfPin");
        shelf.Menu(shelf.Titles.IndexOf("qzx notes.txt"), "QuickSearchShelfPin");
        Assert.Equal([InstalledApp.ShellPrefix + "qzx.editor!App", Notes], shelf.Settings.Pins.Select(pin => pin.Target));

        Box(shelf.Window).Text = "";
        shelf.Refresh();
        shelf.Menu(0, "QuickSearchShelfUnpin");
        Assert.Equal([Notes], shelf.Settings.Pins.Select(pin => pin.Target));
    });

    [Fact]
    public void OnlyAFileResultCanBeDraggedOut() => Use(shelf =>
    {
        shelf.Type("qzx");
        var draggable = shelf.Lines.Where(line => Get<string?>(line, "DragPath") is not null).Select(line => Get<string>(line, "Title"));
        Assert.Equal(["qzx notes.txt"], draggable); // not the app, the link to an app or the web search
    });

    [Fact]
    public void DraggingAFileOutCopiesItOnlyAndGetsOutOfTheWay() => Use(shelf =>
    {
        var seen = new List<string>();
        Set(shelf.Window, "_drag", (Action<DependencyObject, IDataObject, DragDropEffects, Action>)((_, data, effects, started) =>
        {
            Assert.Equal([Notes], (string[])data.GetData(DataFormats.FileDrop));
            Assert.Equal(DragDropEffects.Copy, effects);
            Assert.NotEqual(Visibility.Hidden, shelf.Window.Visibility);
            started();
            Assert.Equal(Visibility.Hidden, shelf.Window.Visibility);
            Assert.True(Get2<bool>(shelf.Window, "KeepOpenWhenDeactivated")); // losing the focus to the target must not end the drag
            seen.Add("dragged");
        }));
        Call(shelf.Window, "DragOut", shelf.Window, Notes);
        Assert.Equal(["dragged"], seen);
        Assert.False(Get2<bool>(shelf.Window, "KeepOpenWhenDeactivated"));
    });

    private static T Get2<T>(object owner, string name) =>
        (T)owner.GetType().GetProperty(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner)!;
}
