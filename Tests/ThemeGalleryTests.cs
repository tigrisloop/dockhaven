using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The theme gallery against a made-up index and made-up files: nothing here touches the network.</summary>
public sealed class ThemeGalleryTests : IDisposable
{
    private static readonly Uri Address = new("https://themes.example/gallery/index.json");
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("dockhaven-gallery-test-");

    public void Dispose() => _root.Delete(true);

    internal static byte[] Theme(string name = "Night Garden") => Encoding.UTF8.GetBytes($$"""
        {
          "format": "dockhaven-theme", "version": 1, "name": "{{name}}", "base": "dark",
          "dockTop": "#FF1B2A22", "dockBottom": "#FF101A15", "tile": "#FF24382D", "tileStroke": "#33FFFFFF",
          "text": "#FFF2FFF6", "textSecondary": "#FFA9C7B5", "accent": "#FF7BE0A1", "popup": "#FF15221B", "edge": "#44FFFFFF"
        }
        """);

    internal static Dictionary<string, object> Entry(byte[] theme, string id = "night-garden", string name = "Night Garden",
        string url = "themes/night.dockhaven-theme") => new()
    {
        ["id"] = id, ["name"] = name, ["author"] = "Someone", ["url"] = url, ["size"] = theme.Length,
        ["sha256"] = Convert.ToHexString(SHA256.HashData(theme)).ToLowerInvariant()
    };

    internal static byte[] Index(params Dictionary<string, object>[] themes) => JsonSerializer.SerializeToUtf8Bytes(
        new Dictionary<string, object> { ["format"] = "dockhaven-theme-index", ["version"] = 1, ["themes"] = themes });

    /// <summary>A stand-in for the web: answers from a table and writes down what was asked.</summary>
    internal sealed class Web : HttpMessageHandler
    {
        internal readonly Dictionary<string, byte[]> Files = [];
        internal readonly List<Uri> Asked = [];
        internal Uri? EndsAt; // where a redirect led

        internal TaskCompletionSource? Hold; // while set, an answer waits for it, whatever the caller cancels

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!);
            if (Hold is { } hold) await hold.Task;
            if (!Files.TryGetValue(request.RequestUri!.AbsoluteUri, out var bytes))
                return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request };
            if (EndsAt is not null) request.RequestUri = EndsAt;
            return new HttpResponseMessage { RequestMessage = request, Content = new ByteArrayContent(bytes) };
        }
    }

    private ThemeGallery Gallery(Web web) => new(web, _root.FullName);

    private static GalleryEntry Listed(byte[] theme, string id = "night-garden", string name = "Night Garden") =>
        ThemeGallery.ParseIndex(Index(Entry(theme, id, name)), Address).Index!.Themes.Single();

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("http://themes.example/index.json")]
    [InlineData("ftp://themes.example/index.json")]
    [InlineData("file:///C:/index.json")]
    [InlineData(@"\\server\share\index.json")]
    [InlineData("themes.example/index.json")]
    [InlineData("https://user:secret@themes.example/index.json")]
    public void OnlyAPlainHttpsAddressCounts(string? text) => Assert.Null(ThemeGallery.AddressOf(text));

    [Fact]
    public void AGoodIndexIsReadAndItsAddressesResolved()
    {
        var theme = Theme();
        var (index, problem) = ThemeGallery.ParseIndex(Index(Entry(theme)), Address);

        Assert.Null(problem);
        var entry = Assert.Single(index!.Themes);
        Assert.Equal(0, index.Skipped);
        Assert.Equal("https://themes.example/gallery/themes/night.dockhaven-theme", entry.Download.AbsoluteUri);
        Assert.Equal(("night-garden", "Night Garden", "Someone", theme.Length), (entry.Id, entry.Name, entry.Author, entry.Size));
        Assert.Equal(SHA256.HashData(theme), entry.Digest);
    }

    public static TheoryData<string, object?> BadFields => new()
    {
        { "id", "Night Garden" }, { "id", "../night" }, { "id", null }, { "id", new string('a', 65) },
        { "name", "" }, { "name", 4 },
        { "url", "http://themes.example/night.dockhaven-theme" }, { "url", "night.exe" }, { "url", "night.dockhaven-theme.exe" },
        { "url", "file:///C:/night.dockhaven-theme" }, { "url", "https://a:b@themes.example/night.dockhaven-theme" }, { "url", null },
        { "size", 0 }, { "size", -1 }, { "size", ThemeFile.MaxBytes + 1 }, { "size", "400" }, { "size", null },
        { "sha256", null }, { "sha256", "" }, { "sha256", new string('a', 63) }, { "sha256", new string('a', 65) }, { "sha256", new string('g', 64) }
    };

    [Theory]
    [MemberData(nameof(BadFields))]
    public void AnEntryThatCannotBeCheckedIsLeftOut(string field, object? value)
    {
        var bad = Entry(Theme());
        if (value is null) bad.Remove(field);
        else bad[field] = value;

        var (index, problem) = ThemeGallery.ParseIndex(Index(bad, Entry(Theme(), "other")), Address);

        Assert.Null(problem);
        Assert.Equal("other", Assert.Single(index!.Themes).Id);
        Assert.Equal(1, index.Skipped);
    }

    [Fact]
    public void ASecondEntryOfTheSameIdIsLeftOutAndNamesAreCleaned()
    {
        var entry = Entry(Theme(), name: "Night‮ Gar\nden" + new string('x', 100));
        var (index, _) = ThemeGallery.ParseIndex(Index(entry, Entry(Theme(), name: "Again")), Address);

        var only = Assert.Single(index!.Themes);
        Assert.Equal(ThemeFile.MaxNameLength, only.Name.Length);
        Assert.DoesNotContain('‮', only.Name);
        Assert.DoesNotContain('\n', only.Name);
        Assert.Equal(1, index.Skipped);
    }

    [Theory]
    [InlineData("", "ThemeGalleryProblemIndex")]
    [InlineData("<html></html>", "ThemeGalleryProblemIndex")]
    [InlineData("[]", "ThemeGalleryProblemIndex")]
    [InlineData("""{"format":"something","version":1,"themes":[]}""", "ThemeGalleryProblemIndex")]
    [InlineData("""{"format":"dockhaven-theme-index","version":1}""", "ThemeGalleryProblemIndex")]
    [InlineData("""{"format":"dockhaven-theme-index","version":1,"themes":[],"themes":[]}""", "ThemeGalleryProblemIndex")]
    [InlineData("""{"format":"dockhaven-theme-index","version":2,"themes":[]}""", "ThemeGalleryProblemNewer")]
    public void WhatIsNoIndexIsRefused(string json, string key)
    {
        var (index, problem) = ThemeGallery.ParseIndex(Encoding.UTF8.GetBytes(json), Address);
        Assert.Null(index);
        Assert.Equal(key, problem!.Key);
    }

    /// <summary>A half character written as an escape: reading such a text throws, and that must not reach the program.</summary>
    [Fact]
    public void ABrokenTextIsRefusedNotThrown()
    {
        var index = Encoding.UTF8.GetString(Index(Entry(Theme()))).Replace("Night Garden", "\\ud800");
        Assert.Equal("ThemeGalleryProblemIndex", ThemeGallery.ParseIndex(Encoding.UTF8.GetBytes(index), Address).Problem!.Key);
        Assert.Equal("ThemeProblemNotTheme", ThemeFile.Parse(Encoding.UTF8.GetString(Theme("\\ud800"))).Problem!.Key);
    }

    [Fact]
    public async Task AnIndexOverTheLimitIsRefused()
    {
        var web = new Web { Files = { [Address.AbsoluteUri] = new byte[ThemeGallery.MaxIndexBytes + 1] } };

        var (index, problem) = await Gallery(web).LoadAsync(Address);

        Assert.Null(index);
        Assert.Equal("ThemeGalleryProblemTooBig", problem!.Key);
    }

    [Fact]
    public async Task TheIndexComesFromTheAddressAndAFailureNamesTheHost()
    {
        var web = new Web { Files = { [Address.AbsoluteUri] = Index(Entry(Theme())) } };
        Assert.Single((await Gallery(web).LoadAsync(Address)).Index!.Themes);
        Assert.Equal(Address, Assert.Single(web.Asked));

        var (index, problem) = await Gallery(new Web()).LoadAsync(Address);
        Assert.Null(index);
        Assert.Equal("ThemeGalleryProblemDownload", problem!.Key);
        Assert.Equal("themes.example", Assert.Single(problem.Values));
    }

    [Fact]
    public async Task ARedirectAwayFromHttpsIsRefused()
    {
        var theme = Theme();
        var web = new Web { Files = { [Address.AbsoluteUri] = Index(Entry(theme)) }, EndsAt = new("http://themes.example/index.json") };
        Assert.Equal("ThemeGalleryProblemDownload", (await Gallery(web).LoadAsync(Address)).Problem!.Key);

        var entry = Listed(theme);
        web.Files[entry.Download.AbsoluteUri] = theme;
        var (file, problem) = await Gallery(web).DownloadAsync(entry);
        Assert.Null(file);
        Assert.Equal("ThemeGalleryProblemDownload", problem!.Key);
    }

    [Fact]
    public async Task AThemeThatMatchesIsReadAndNoFileStaysBehind()
    {
        var theme = Theme();
        var entry = Listed(theme);
        var web = new Web { Files = { [entry.Download.AbsoluteUri] = theme } };

        var (file, problem) = await Gallery(web).DownloadAsync(entry);

        Assert.Null(problem);
        Assert.Equal("Night Garden", file!.Name);
        Assert.Empty(_root.GetFiles("*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("longer")]
    [InlineData("shorter")]
    public async Task AFileThatDoesNotMatchTheIndexIsRefused(string how)
    {
        var theme = Theme();
        var entry = Listed(theme);
        byte[] served = how switch { "changed" => Theme("Night Gardem"), "longer" => [.. theme, (byte)' '], _ => theme[..^1] };
        var web = new Web { Files = { [entry.Download.AbsoluteUri] = served } };

        var (file, problem) = await Gallery(web).DownloadAsync(entry);

        Assert.Null(file);
        Assert.Equal("ThemeGalleryProblemCheck", problem!.Key);
        Assert.Empty(_root.GetFiles("*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task AMatchingFileStillPassesTheChecksOfAnImport()
    {
        var bytes = Encoding.UTF8.GetBytes("""{"format":"dockhaven-theme","version":1,"name":"x","base":"dark"}""");
        var entry = Listed(bytes);
        var web = new Web { Files = { [entry.Download.AbsoluteUri] = bytes } };

        var (file, problem) = await Gallery(web).DownloadAsync(entry);

        Assert.Null(file);
        Assert.Equal("ThemeProblemField", problem!.Key);
    }

    /// <summary>Matches its hash and reads as a theme, but its text cannot be read on its own surfaces.</summary>
    [Fact]
    public async Task AThemeTooFaintToReadIsRefused()
    {
        var faint = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Theme()).Replace("#FFF2FFF6", "#FF303030"));
        var entry = Listed(faint);
        var web = new Web { Files = { [entry.Download.AbsoluteUri] = faint } };

        var (file, problem) = await Gallery(web).DownloadAsync(entry);

        Assert.Null(file);
        Assert.Equal("ThemeProblemContrast", problem!.Key);
    }

    private static ThemeFile Read(string name) => ThemeFile.Parse(Encoding.UTF8.GetString(Theme(name))).Theme!;

    private static DockSettings Installed(DockSettings before, string id, string name) =>
        ThemeGallery.Keep(before, Listed(Theme(name), id, name), Read(name));

    [Fact]
    public void KeepingAThemeWritesItDownAsTheGallerysOwn()
    {
        var after = Installed(new DockSettings(), "night-garden", "Night Garden");

        Assert.Equal(Read("Night Garden").Id, Assert.Single(after.CustomThemes!).Id);
        var record = Assert.Single(after.ThemeGallery!.Installed!);
        Assert.Equal(("night-garden", Read("Night Garden").Id, true), (record.Id, record.ThemeId, record.Own));
        Assert.Equal(GalleryState.Installed, ThemeGallery.StateOf(after, Listed(Theme("Night Garden"), "night-garden", "Night Garden")));
        Assert.Equal(GalleryState.Update, ThemeGallery.StateOf(after, Listed(Theme("Night Garden 2"), "night-garden", "Night Garden")));
        Assert.Equal(GalleryState.New, ThemeGallery.StateOf(after, Listed(Theme("Sea"), "sea", "Sea")));
    }

    [Fact]
    public void AnUpdateTakesThePlaceOfTheOldTheme()
    {
        var full = new DockSettings();
        for (var i = 0; i < ThemeFile.MaxCustomThemes; i++) full = Installed(full, "theme-" + i, "Theme " + i);

        var after = Installed(full, "theme-3", "Theme 3 new");

        Assert.Equal(ThemeFile.MaxCustomThemes, after.CustomThemes!.Count);
        Assert.DoesNotContain(after.CustomThemes, theme => theme.Name == "Theme 3");
        Assert.Contains(after.CustomThemes, theme => theme.Name == "Theme 3 new");
        Assert.Equal(ThemeFile.MaxCustomThemes, after.ThemeGallery!.Installed!.Count);
    }

    [Fact]
    public void UninstallRemovesItsOwnThemeAndTheDockInUseFallsBackToGlass()
    {
        var settings = Installed(new DockSettings(CustomThemes: [Read("Mine")]), "sea", "Sea") with { Style = Read("Sea").Id };

        var after = ThemeGallery.Uninstall(settings, "sea");

        Assert.Equal("Mine", Assert.Single(after.CustomThemes!).Name);
        Assert.Equal(ThemeStyles.Glass, after.Style);
        Assert.Empty(after.ThemeGallery!.Installed!);
        Assert.Equal("black", ThemeGallery.Uninstall(settings with { Style = "black" }, "sea").Style);
        Assert.Same(settings, ThemeGallery.Uninstall(settings, "never-installed"));
    }

    [Fact]
    public void AThemeThePersonAlreadyHadIsNeverRemoved()
    {
        var settings = Installed(new DockSettings(CustomThemes: [Read("Mine")]), "mine", "Mine");

        Assert.False(Assert.Single(settings.ThemeGallery!.Installed!).Own);
        Assert.Equal("Mine", Assert.Single(ThemeGallery.Uninstall(settings, "mine").CustomThemes!).Name);
        // Nor by an update of that entry.
        Assert.Equal(2, Installed(settings, "mine", "Mine again").CustomThemes!.Count);
    }

    [Fact]
    public void TwoEntriesWithOneThemeShareItUntilBothAreGone()
    {
        var settings = Installed(Installed(new DockSettings(), "a", "Same"), "b", "Same");

        var one = ThemeGallery.Uninstall(settings, "a");
        Assert.Single(one.CustomThemes!);
        Assert.Empty(ThemeGallery.Uninstall(one, "b").CustomThemes!);
    }

    [Fact]
    public void AThemeRemovedByHandIsForgotten()
    {
        var settings = Installed(new DockSettings(), "sea", "Sea");

        Assert.Empty(settings.ThemeGallery!.Without(Read("Sea").Id).Installed!);
        var other = settings.ThemeGallery;
        Assert.Same(other, other.Without("custom-00000000"));
    }

    [Fact]
    public void SettingsFromAFileAreCleaned()
    {
        var good = new GalleryTheme("sea", "custom-0123abcd", new string('a', 64), true);
        var cleaned = new ThemeGallerySettings
        {
            Address = "http://themes.example/index.json",
            Installed = [good, good, null!, good with { Id = "../x" }, good with { Id = "y", ThemeId = "black" }, good with { Id = "z", Sha256 = null! }]
        }.Clean();

        Assert.Equal("", cleaned.Address);
        Assert.Equal(good, Assert.Single(cleaned.Installed!));
        Assert.Equal("", new ThemeGallerySettings { Address = null! }.Clean().Address);
        var fine = new ThemeGallerySettings { Address = Address.AbsoluteUri, Installed = [good] };
        Assert.Same(fine.Installed, fine.Clean().Installed);
    }

    [Fact]
    public void AnOldSettingsFileLoadsWithAnEmptyAddress()
    {
        var path = Path.Combine(_root.FullName, "feature-settings.json");
        File.WriteAllText(path, """{"ThemeGallery":{}}""");

        var gallery = new DockSettingsStore(path).Load().Settings.ThemeGallery!;

        Assert.Equal("", gallery.Address);
        Assert.Null(gallery.Installed);
    }

    [Fact]
    public void TheAddressStaysOnThisPc()
    {
        string Folder(string name, string address)
        {
            var folder = _root.CreateSubdirectory(name).FullName;
            var settings = Installed(new DockSettings(), "sea", "Sea");
            settings = settings with { ThemeGallery = settings.ThemeGallery! with { Address = address } };
            Assert.Null(new DockSettingsStore(Path.Combine(folder, "feature-settings.json")).Save(settings));
            return folder;
        }
        static ThemeGallerySettings Saved(string folder) => new DockSettingsStore(Path.Combine(folder, "feature-settings.json")).Load().Settings.ThemeGallery!;

        var theirs = Folder("theirs", "https://theirs.example/index.json");
        var zip = Path.Combine(_root.FullName, "backup.zip");
        SettingsBackup.Export(theirs, zip);
        using (var archive = ZipFile.OpenRead(zip))
        using (var reader = new StreamReader(archive.GetEntry("feature-settings.json")!.Open()))
            Assert.DoesNotContain("theirs.example", reader.ReadToEnd());

        // A backup edited to carry an address, restored onto a PC with its own and onto one without.
        var crafted = Path.Combine(_root.FullName, "crafted.zip");
        using (var archive = ZipFile.Open(crafted, ZipArchiveMode.Create))
        using (var target = archive.CreateEntry("feature-settings.json").Open())
            target.Write(File.ReadAllBytes(Path.Combine(theirs, "feature-settings.json")));

        var mine = Folder("mine", "https://mine.example/index.json");
        SettingsBackup.Import(mine, crafted);
        Assert.Equal("https://mine.example/index.json", Saved(mine).Address);
        Assert.Single(Saved(mine).Installed!);

        var fresh = _root.CreateSubdirectory("fresh").FullName;
        SettingsBackup.Import(fresh, crafted);
        Assert.Equal("", Saved(fresh).Address);
    }
}

/// <summary>The gallery's place in Settings, built and clicked but never shown, against the stand-in web.</summary>
[Collection("UiText")]
public sealed class ThemeGalleryPageTests : IDisposable
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string Address = "https://themes.example/gallery/index.json";
    private static readonly string Download = "https://themes.example/gallery/themes/night.dockhaven-theme";
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("dockhaven-gallery-page-");
    private readonly ThemeGalleryTests.Web _web = new();

    public void Dispose()
    {
        ThemeStyles.SetCustom(null);
        _root.Delete(true);
    }

    private sealed class Page
    {
        internal required SettingsWindow Window;
        internal required ApplicationPreferences Preferences;
        internal required StackPanel Panel;
        internal ThemeFile? Tried;
        internal Func<DockSettings, DockSettings>? Keeping;

        internal T One<T>(string name) where T : FrameworkElement => All<T>(Panel).Single(element => element.Name == name);
        internal TextBox Box => One<TextBox>("ThemeGalleryAddress");
        internal Button Show => One<Button>("ThemeGalleryShow");
        internal string Status => One<TextBlock>("ThemeGalleryStatus").Text;
        internal List<Button> Buttons(string list) => All<Button>(One<StackPanel>(list)).ToList();
        internal List<string> Lines(string list) => All<TextBlock>(One<StackPanel>(list)).Select(text => text.Text).ToList();
        internal void Refresh()
        {
            foreach (var refresh in (List<Action>)typeof(SettingsWindow).GetField("_featureRefreshes", Hidden)!.GetValue(Window)!) refresh();
        }
    }

    private static IEnumerable<T> All<T>(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T found) yield return found;
            foreach (var deeper in All<T>(child)) yield return deeper;
        }
    }

    private Page Build(string address = "")
    {
        var preferences = new ApplicationPreferences(new DockSettingsStore(Path.Combine(_root.FullName, "feature-settings.json")));
        Assert.Null(preferences.Save(preferences.Current with { ThemeGallery = new() { Address = address } }));
        // Not constructed, like the screen reader test: the real window reads this PC.
        var window = (SettingsWindow)RuntimeHelpers.GetUninitializedObject(typeof(SettingsWindow));
        var page = new Page { Window = window, Preferences = preferences, Panel = new StackPanel() };
        void Set(string field, object value) => typeof(SettingsWindow).GetField(field, Hidden)!.SetValue(window, value);
        Set("_preferences", preferences);
        Set("_featureRefreshes", new List<Action>());
        var tabs = new TabControl();
        var appearance = new TabItem();
        var extras = new TabItem();
        tabs.Items.Add(appearance);
        tabs.Items.Add(extras);
        tabs.SelectedItem = extras;
        Set("SettingsTabs", tabs);
        Set("AppearanceTab", appearance);
        Set("DockExtrasTab", extras);
        Set("StylePicker", new WrapPanel());
        Set("ThemeRemoveButton", new Button());
        Set("_gallery", (Func<ThemeGallery>)(() => new ThemeGallery(_web, Path.Combine(_root.FullName, "download"))));
        Set("_tryGallery", (Func<ThemeFile, Func<DockSettings, DockSettings>, bool>)((file, keeping) =>
        {
            page.Tried = file;
            page.Keeping = keeping;
            return true;
        }));
        FeaturePages.ById("ThemeGallery")!.Builder!.Invoke(window, [page.Panel]);
        return page;
    }

    private static void Run(Action body) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try { body(); }
        finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
    });

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static void Until(Func<bool> done)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), "the page did not answer");
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(5);
        }
    }

    private void Serve(byte[] theme, byte[]? served = null)
    {
        _web.Files[Address] = ThemeGalleryTests.Index(ThemeGalleryTests.Entry(theme));
        _web.Files[Download] = served ?? theme;
    }

    [Fact]
    public void NothingIsAskedWithoutAnAddressOrBeforeTheButton() => Run(() =>
    {
        var page = Build();
        Assert.False(page.Show.IsEnabled);
        Click(page.Show);
        page.Box.Text = Address;
        Assert.True(page.Show.IsEnabled);
        Assert.Empty(_web.Asked);

        Build(Address);
        Assert.Empty(_web.Asked);
    });

    [Fact]
    public void AnAddressThatIsNotHttpsIsNotSavedOrAsked() => Run(() =>
    {
        var page = Build();
        page.Box.Text = "http://themes.example/index.json";
        Click(page.Show);

        Assert.Equal(UiText.Get("ThemeGalleryBadAddress"), page.Status);
        Assert.Equal("", page.Preferences.Current.ThemeGallery!.Address);
        Assert.Empty(_web.Asked);
    });

    [Fact]
    public void AThemeIsListedInstalledAndUninstalled() => Run(() =>
    {
        Serve(ThemeGalleryTests.Theme());
        var page = Build();
        page.Box.Text = " " + Address + " ";
        Click(page.Show);
        Until(() => page.Buttons("ThemeGalleryList").Count == 1);

        Assert.Equal(Address, page.Preferences.Current.ThemeGallery!.Address);
        Assert.Equal(string.Format(UiText.Get("ThemeGalleryFrom"), "themes.example"), page.Status);
        Assert.Contains("Night Garden", page.Lines("ThemeGalleryList"));
        Assert.Empty(page.Buttons("ThemeGalleryMine"));

        Click(page.Buttons("ThemeGalleryList")[0]);
        Until(() => page.Tried is not null);
        Assert.Equal("Night Garden", page.Tried!.Name);
        Assert.Null(page.Preferences.Current.CustomThemes); // nothing is saved until Keep

        // What Keep does.
        Assert.Null(page.Preferences.Save(page.Keeping!(page.Preferences.Current) with { Style = page.Tried.Id }));
        page.Refresh();
        Assert.Empty(page.Buttons("ThemeGalleryList"));
        Assert.Contains(UiText.Get("ThemeGalleryHave"), string.Join(" ", page.Lines("ThemeGalleryList")));
        var uninstall = Assert.Single(page.Buttons("ThemeGalleryMine"));

        Click(uninstall);
        page.Refresh();
        Assert.Empty(page.Preferences.Current.CustomThemes!);
        Assert.Equal(ThemeStyles.Glass, page.Preferences.Current.Style);
        Assert.Empty(page.Buttons("ThemeGalleryMine"));
        Assert.Single(page.Buttons("ThemeGalleryList"));
    });

    [Fact]
    public void AFileThatDoesNotMatchIsNeverTried() => Run(() =>
    {
        Serve(ThemeGalleryTests.Theme(), served: ThemeGalleryTests.Theme("Night Gardem"));
        var page = Build(Address);
        Click(page.Show);
        Until(() => page.Buttons("ThemeGalleryList").Count == 1);

        Click(page.Buttons("ThemeGalleryList")[0]);
        Until(() => page.Status == UiText.Get("ThemeGalleryProblemCheck"));

        Assert.Null(page.Tried);
    });

    /// <summary>Changes the page under a request that is still waiting.</summary>
    private static void Change(Page page, string how)
    {
        var tabs = (TabControl)typeof(SettingsWindow).GetField("SettingsTabs", Hidden)!.GetValue(page.Window)!;
        if (how == "address") page.Box.Text = "https://other.example/index.json";
        else if (how == "tab") tabs.SelectedIndex = 0;
        else if (how == "rebuild") FeaturePages.ById("ThemeGallery")!.Builder!.Invoke(page.Window, [new StackPanel()]);
        else typeof(Window).GetMethod("OnClosed", Hidden)!.Invoke(page.Window, [EventArgs.Empty]);
    }

    private static void Settle()
    {
        var clock = Stopwatch.StartNew();
        Until(() => clock.ElapsedMilliseconds > 300);
    }

    [Theory]
    [InlineData("address")]
    [InlineData("tab")]
    [InlineData("rebuild")]
    [InlineData("closed")]
    public void ALateThemeIsNotPutOnAChangedPage(string how) => Run(() =>
    {
        Serve(ThemeGalleryTests.Theme());
        var page = Build(Address);
        Click(page.Show);
        Until(() => page.Buttons("ThemeGalleryList").Count == 1);
        var hold = _web.Hold = new TaskCompletionSource();
        Click(page.Buttons("ThemeGalleryList")[0]);

        Change(page, how);
        Assert.Equal("", page.Status); // nothing is loading any more
        hold.SetResult();
        Settle();

        Assert.Null(page.Tried);
        Assert.Equal("", page.Status);
    });

    [Theory]
    [InlineData("address")]
    [InlineData("tab")]
    [InlineData("rebuild")]
    [InlineData("closed")]
    public void ALateListIsNotShownOnAChangedPage(string how) => Run(() =>
    {
        Serve(ThemeGalleryTests.Theme());
        var page = Build(Address);
        var hold = _web.Hold = new TaskCompletionSource();
        Click(page.Show);

        Change(page, how);
        hold.SetResult();
        Settle();

        Assert.Empty(page.Buttons("ThemeGalleryList"));
        Assert.Equal("", page.Status);
    });

    [Fact]
    public void ADroppedRequestDoesNotBlockTheNextOne() => Run(() =>
    {
        Serve(ThemeGalleryTests.Theme());
        var page = Build(Address);
        Click(page.Show);
        Until(() => page.Buttons("ThemeGalleryList").Count == 1);
        var hold = _web.Hold = new TaskCompletionSource();
        Click(page.Buttons("ThemeGalleryList")[0]);
        Change(page, "tab");

        _web.Hold = null;
        Click(page.Buttons("ThemeGalleryList")[0]);
        Until(() => page.Tried is not null);
        hold.SetResult();
        Settle();
    });

    [Fact]
    public void ChangingTheAddressClearsTheList() => Run(() =>
    {
        Serve(ThemeGalleryTests.Theme());
        var page = Build(Address);
        Click(page.Show);
        Until(() => page.Buttons("ThemeGalleryList").Count == 1);

        page.Box.Text = "https://other.example/index.json";

        Assert.Empty(page.Buttons("ThemeGalleryList"));
        Assert.Equal("", page.Status);
    });
}
