using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;
using static Dockhaven.Tests.CaptureMarksTests;
using static Dockhaven.Tests.QuickSearchHarness;

namespace Dockhaven.Tests;

/// <summary>What feeds screenshot history (the editor), what shows it (Quick Search) and its place in Settings.</summary>
[Collection("UiText")]
public sealed class CaptureHistoryUiTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("dockhaven-f32-ui-").FullName;
    private bool _on = true;
    private DateTime _now = new(2026, 12, 30, 10, 0, 0);

    public void Dispose() => Directory.Delete(_root, true);

    private CaptureHistory History(string text = "Dear all\nThe harbour invoice is 4471") =>
        new(() => Path.Combine(_root, "capture-history"), () => _on, _ => text, () => _now = _now.AddSeconds(1));

    private static BitmapSource Page() => Picture(400, 300, (x, y) => (x + y) % 2 == 0 ? Colors.Black : Colors.White);

    private static void Edit(bool keepable, Action<CaptureEditorWindow, List<(Color[][] Picture, string? Previous)>, Sent> body) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        using var sent = new Sent();
        var kept = new List<(Color[][], string?)>();
        var to = sent.To with { Keep = (picture, previous) => { kept.Add((Pixels(picture), previous)); return "id" + kept.Count; } };
        var editor = new CaptureEditorWindow(Page(), () => true, to) { Keepable = keepable };
        try { body(editor, kept, sent); }
        finally { editor.Close(); }
    });

    [Fact]
    public void WhatLeavesTheEditorIsKeptWithItsMarksAndReplacesTheEarlierVersion() => Edit(keepable: true, (editor, kept, sent) =>
    {
        Assert.Empty(kept); // taking the capture keeps nothing by itself
        editor.Command(Key.C, ModifierKeys.Control);
        Assert.Null(Assert.Single(kept).Previous);

        editor.Tool = MarkKind.Cover;
        editor.Press(new Point(10, 10));
        editor.Release(new Point(200, 100));
        editor.Command(Key.S, ModifierKeys.Control);
        Assert.Equal("id1", kept[1].Previous);
        Assert.NotEqual(kept[0].Picture, kept[1].Picture);
        Assert.Equal(Pixels(editor.Shown!), kept[1].Picture);

        editor.Command(Key.P, ModifierKeys.Control);
        Assert.Equal("id2", kept[2].Previous);
        Assert.Equal(sent.Pinned[0], kept[2].Picture);
    });

    [Fact]
    public void TheKeptFileHasTheCoverInItsPixels() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        using var sent = new Sent();
        var history = History();
        var editor = new CaptureEditorWindow(Page(), () => true, sent.To with { Keep = history.Keep }) { Keepable = true };
        try
        {
            editor.Tool = MarkKind.Cover;
            editor.Press(new Point(10, 10));
            editor.Release(new Point(200, 100));
            editor.Command(Key.C, ModifierKeys.Control);
            history.Wait();
            var file = Assert.Single(Directory.GetFiles(Path.Combine(_root, "capture-history"), "*.png"));
            using var stream = File.OpenRead(file);
            var stored = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Assert.Equal(sent.Copied[0], Pixels(stored));
        }
        finally { editor.Close(); }
    });

    [Fact]
    public void ACaptureOfAnExcludedAppIsNeverHandedOver() => Edit(keepable: false, (editor, kept, _) =>
    {
        editor.Command(Key.C, ModifierKeys.Control);
        editor.Command(Key.S, ModifierKeys.Control);
        editor.Command(Key.P, ModifierKeys.Control);
        Assert.Empty(kept);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APinCarriesWhetherItsCaptureMayBeKept(bool keepable) => Edit(keepable, (editor, _, sent) =>
    {
        editor.Command(Key.P, ModifierKeys.Control);
        Assert.Equal([keepable], sent.PinnedKeepable);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnEditorOrPinThatMayNotBeKeptIsRecognisedByItsWindow(bool keepable) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        using var sent = new Sent();
        var editor = new CaptureEditorWindow(Page(), () => true, sent.To) { Keepable = keepable };
        var pin = PinnedCaptureWindow.TryCreate(Page(), sent.To, keepable)!;
        var other = new Window();
        try
        {
            Assert.Equal(!keepable, CaptureEditorWindow.HoldsUnkept(new WindowInteropHelper(editor).EnsureHandle()));
            Assert.Equal(!keepable, CaptureEditorWindow.HoldsUnkept(new WindowInteropHelper(pin).EnsureHandle()));
            Assert.False(CaptureEditorWindow.HoldsUnkept(new WindowInteropHelper(other).EnsureHandle()));
            Assert.False(CaptureEditorWindow.HoldsUnkept(0));
        }
        finally
        {
            editor.Close();
            pin.Close();
            other.Close();
        }
    });

    [Fact]
    public void WhatDidNotLeaveIsNotKept() => Edit(keepable: true, (editor, kept, sent) =>
    {
        sent.ClipboardBusy = sent.PinsFull = true;
        editor.Command(Key.C, ModifierKeys.Control);
        editor.Command(Key.P, ModifierKeys.Control);
        Assert.Empty(kept);
    });

    [Fact]
    public void TheSourceGivesThreeAtMostWithTheLineThatMatched() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var history = History();
        for (var i = 0; i < 4; i++) history.Keep(Page(), null);
        history.Wait();
        var source = Assert.Single(CaptureHistorySource.When(history));
        Assert.True(source.Files);
        var found = source.Find("invoice", default)!.Cast<CaptureResult>().ToList();
        Assert.Equal(3, found.Count);
        Assert.All(found, f => Assert.Equal("The harbour invoice is 4471", f.Title));
        Assert.Empty(source.Find("i", default)!);

        _on = false;
        Assert.Empty(CaptureHistorySource.When(history));
    });

    private sealed class Fixed(params QuickResult[] rows) : IQuickSource
    {
        public IReadOnlyList<QuickResult> Find(string query, CancellationToken cancel) => rows;
    }

    [Fact]
    public async Task CapturesStandUnderTheRestAndOverTheWebSearch()
    {
        var capture = new CaptureResult(@"C:\h\a.png", "harbour invoice", _now);
        var app = new AppResult(new InstalledApp("Harbour", "harbour"), 0);
        var web = new WebResult("web", "Search the web", "", "https://example.com", Keyword: false);
        QuickSnapshot? last = null;
        await new QuickSearchEngine(new Fixed(web), new Fixed(capture), new Fixed(app)).SearchAsync("harbour", found => last = found, default);
        Assert.Equal([app.Id, capture.Id, web.Id], last!.Results.Select(r => r.Id));
    }

    [Fact]
    public void ACaptureFoundInQuickSearchOpensInThePreview()
    {
        CaptureHistory? history = null;
        string? id = null;
        Sta.Run(() =>
        {
            TestApplication.Ensure();
            history = History();
            id = history.Keep(Page(), null);
            history.Wait();
        });
        Run(window =>
        {
            var opened = new List<string>();
            typeof(OverlayWindow).GetField("_dismissing", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window, true);
            Set(window, "_engine", new QuickSearchEngine([.. CaptureHistorySource.When(history!)]));
            Set(window, "_preview", (Action<string>)opened.Add);
            Set(window, "_history", new QuickSearchHistory(() => Path.Combine(_root, "searches.json"), () => false));
            Box(window).Text = "harbour";
            typeof(QuickSearchWindow).GetMethod("Press", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, [Key.Enter]);
            Pump(() => opened.Count > 0);
            Assert.Equal([history!.PathOf(id!)], opened);
        });
    }

    [Fact]
    public void TheSettingsSwitchClearAndLanguageLink() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var history = History();
        history.Keep(Page(), null);
        history.Wait();
        var settings = new CaptureHistorySettings();
        var readable = false;
        (string Text, bool Error)? said = null;
        var opened = new List<string>();
        var panel = new StackPanel();
        var show = SettingsWindow.CaptureHistoryControls(panel, () => settings, change => settings = change(settings).Clean(),
            (text, error) => said = (text, error), history, () => readable, opened.Add);
        show();
        var all = ScreenReader.Walk(panel).ToList();
        var on = all.OfType<CheckBox>().Single();
        var buttons = all.OfType<Button>().ToList();
        Assert.All(buttons.Cast<DependencyObject>().Append(on), c => Assert.NotEmpty(AutomationProperties.GetName(c)));
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        Assert.False(on.IsChecked);
        on.IsChecked = true;
        Assert.True(settings.Enabled);
        on.IsChecked = false;
        Assert.False(settings.Enabled);

        var language = buttons[1];
        var note = (FrameworkElement)language.Parent;
        Assert.Equal(Visibility.Visible, note.Visibility);
        Click(language);
        Assert.Equal(["ms-settings:regionlanguage"], opened);
        Assert.True(ShortcutPolicy.Allowed(opened[0]));
        readable = true;
        show();
        Assert.Equal(Visibility.Collapsed, note.Visibility);

        Click(buttons[0]);
        Assert.False(said!.Value.Error);
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "capture-history"), "*.png"));
    });

    [Fact]
    public void ThePlaceIsInSettings() => Assert.NotNull(FeaturePages.ById("CaptureHistory")!.Builder);

    [Fact]
    public void TheTextsWaitInThreeLanguages()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root!, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        var file = Path.Combine(root!, "tools", "pending-strings", "F32.json");
        var sources = string.Concat(new[] { "CaptureEditorWindow.cs", "QuickSearch.Captures.cs", "SettingsWindow.CaptureHistory.cs" }
            .Select(name => File.ReadAllText(Path.Combine(root!, name))));
        var used = System.Text.RegularExpressions.Regex.Matches(sources, "\"(CaptureHistory[A-Z][A-Za-z]+)\"").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(used);
        // Once the texts are imported the pending file goes; then UiText must have them.
        var texts = File.Exists(file) ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(file))! : null;
        Assert.All(used, key =>
        {
            if (texts is not null && texts.TryGetValue(key, out var entry))
                Assert.All(new[] { "tr", "en", "ar" }, code => Assert.False(string.IsNullOrWhiteSpace(entry[code])));
            else Assert.NotEqual(key, UiText.Get(key));
        });
    }
}
