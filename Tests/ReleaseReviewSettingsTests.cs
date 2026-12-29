using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;

namespace Dockhaven.Tests;

/// <summary>A restore loads every file of a backup as the dock would before it replaces any, and takes no private value from it.</summary>
public sealed class RestoreLoadsFirstTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("dockhaven-loadfirst-");

    // The restored paths stay marked (RestoredFiles): they are this test's own folders.
    public void Dispose() => _root.Delete(true);

    private static void Restore(string folder, params (string Name, string Json)[] files) =>
        SettingsBackup.Restore(folder, files.ToDictionary(file => file.Name, file => Encoding.UTF8.GetBytes(file.Json)));

    private string Pc(params (string Name, string Json)[] files)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root.FullName, Guid.NewGuid().ToString("N"))).FullName;
        foreach (var (name, json) in files) File.WriteAllText(Path.Combine(folder, name), json);
        return folder;
    }

    private static JsonNode Saved(string folder, string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(folder, name)))!;

    [Theory]
    [InlineData("feature-settings.json", """{ "FileSearch": { "EverythingOff": "yes" } }""")]
    [InlineData("feature-settings.json", """{ "PinOrder": ["a", "a"] }""")]
    [InlineData("settings.json", """{ "Size": "large" }""")]
    [InlineData("desktop-widgets.json", """{ "Items": "none" }""")]
    [InlineData("launchpad.json", """{ "Items": 5 }""")]
    [InlineData("wallpaper-library.json", """{ "Videos": [], "PlaylistCursor": "one" }""")]
    [InlineData("desktop-shelves.json", """{ "Shelves": [ { "Places": 5 } ] }""")]
    public void ABackupWithAFileThatCannotBeLoadedChangesNothing(string name, string json)
    {
        const string Widgets = """{ "Items": [] }""";
        const string Settings = """{ "Size": 40 }""";
        var folder = Pc(("settings.json", Settings), ("desktop-widgets.json", Widgets));
        var good = name == "settings.json" ? ("desktop-widgets.json", """{ "Items": [ { "Id": "n", "Kind": "note" } ] }""") : ("settings.json", """{ "Size": 50 }""");

        Assert.Throws<InvalidDataException>(() => Restore(folder, good, (name, json)));

        Assert.Equal(Settings, File.ReadAllText(Path.Combine(folder, "settings.json")));
        Assert.Equal(Widgets, File.ReadAllText(Path.Combine(folder, "desktop-widgets.json")));
        Assert.Equal(["desktop-widgets.json", "settings.json"], Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).Order());
    }

    /// <summary>A hand edit of a value only this PC holds: it cannot be carried over, so it does not stop a good backup.</summary>
    [Fact]
    public void AValueOfThisPcThatCannotBeLoadedDoesNotStopTheRestore()
    {
        var folder = Pc(("settings.json", """{ "Size": 30, "TrayRules": { "path:C:\\x.exe": "Nonsense" } }"""));

        Restore(folder, ("settings.json", """{ "Size": 60 }"""));

        Assert.Equal(60, Preferences.Read(Path.Combine(folder, "settings.json")).Size);
    }

    [Fact]
    public void AFieldANewerVersionAddedIsNoReasonToRefuse()
    {
        var folder = Pc();

        Restore(folder, ("settings.json", """{ "Size": 41, "SomethingNew": "x" }"""),
            ("feature-settings.json", """{ "Theme": "Light", "SomethingNew": { "A": 1 } }"""),
            ("desktop-widgets.json", """{ "Items": [], "SomethingNew": 2 }"""));

        Assert.Equal(41, Saved(folder, "settings.json")["Size"]!.GetValue<int>());
        Assert.Equal("Light", Saved(folder, "feature-settings.json")["Theme"]!.GetValue<string>());
    }

    [Fact]
    public void ABackupHoldsNoMarsAddressAndARestoreKeepsThisPcsOwn()
    {
        const string Address = "https://mars.qzx-private.example/v1";
        var pc = Pc(("feature-settings.json", $$"""{ "Mars": { "Provider": "compatible", "Endpoint": "{{Address}}", "Model": "m", "Custom": [ { "Name": "qzx name", "Prompt": "p" } ] } }"""));
        var zip = Path.Combine(_root.FullName, "backup.zip");

        SettingsBackup.Export(pc, zip);

        using (var archive = ZipFile.OpenRead(zip))
        using (var reader = new StreamReader(archive.GetEntry("feature-settings.json")!.Open()))
        {
            var text = reader.ReadToEnd();
            Assert.DoesNotContain("qzx-private", text);
            Assert.Contains("qzx name", text);      // the person's own actions travel
        }
        SettingsBackup.Import(pc, zip);
        Assert.Equal(Address, Saved(pc, "feature-settings.json")["Mars"]!["Endpoint"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("""{ "Theme": "Dark" }""")]
    [InlineData("""{ "FileSearch": { "ExcludedFolders": [] } }""")]
    public void ARestoreTakesNoExcludedFolderFromABackup(string mine)
    {
        var folder = Pc(("feature-settings.json", mine));

        Restore(folder, ("feature-settings.json", """{ "FileSearch": { "EverythingOff": true, "ExcludedFolders": ["D:\\another-pc"] } }"""));

        var search = new DockSettingsStore(Path.Combine(folder, "feature-settings.json")).Load().Settings.FileSearch!;
        Assert.Empty(search.ExcludedFolders);
        Assert.True(search.EverythingOff);      // the rest of the record is the backup's
    }
}

/// <summary>The calendar feed: a limit on what is read, and never the events of another address than the one that is set.</summary>
public class CalendarFeedFetchTests
{
    private const string Old = "https://old.example/feed.ics", New = "https://new.example/feed.ics";

    private sealed class Server : HttpMessageHandler
    {
        public readonly Dictionary<string, Func<Task<HttpResponseMessage>>> Answers = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => Answers[request.RequestUri!.AbsoluteUri]();
    }

    private static string Calendar(string title) =>
        $"BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:a\r\nSUMMARY:{title}\r\nDTSTART:20260602T090000Z\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

    private static Task<HttpResponseMessage> Ok(string title) => Task.FromResult(new HttpResponseMessage { Content = new StringContent(Calendar(title)) });
    private static Task<HttpResponseMessage> Broken() => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));

    private static (CalendarFeedService Feed, Server Server) Make()
    {
        var server = new Server();
        return (new CalendarFeedService(() => TimeZoneInfo.Utc, new HttpClient(server)), server);
    }

    private static string[] Titles(CalendarFeedService feed) =>
        [.. feed.GetOccurrences(new DateTime(2026, 6, 1), new DateTime(2026, 7, 1)).Select(o => o.Title)];

    /// <summary>A calendar of 24 MB whose length the server does not say.</summary>
    private sealed class Huge : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes(Calendar("huge")));
            var line = Encoding.ASCII.GetBytes("X-PADDING:" + new string('x', 1012) + "\r\n");
            for (var i = 0; i < 24 * 1024; i++) await stream.WriteAsync(line);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [Fact]
    public async Task AnAnswerWithoutEndIsNotRead()
    {
        var (feed, server) = Make();
        server.Answers[Old] = () => Task.FromResult(new HttpResponseMessage { Content = new Huge() });

        await feed.RefreshAsync(Old, CancellationToken.None);

        Assert.NotNull(feed.LastError);
        Assert.Empty(Titles(feed));
    }

    [Fact]
    public async Task APlainHttpAddressStillWorks()
    {
        var (feed, server) = Make();
        server.Answers["http://home.example/feed.ics"] = () => Ok("home");

        await feed.RefreshAsync("http://home.example/feed.ics", CancellationToken.None);

        Assert.Equal(["home"], Titles(feed));
    }

    [Fact]
    public async Task TheEventsOfTheOldAddressGoWhenTheNewOneFails()
    {
        var (feed, server) = Make();
        server.Answers[Old] = () => Ok("old");
        server.Answers[New] = Broken;
        await feed.RefreshAsync(Old, CancellationToken.None);

        await feed.RefreshAsync(New, CancellationToken.None);

        Assert.Empty(Titles(feed));
        Assert.NotNull(feed.LastError);
        Assert.Null(feed.LastUpdated);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASlowAnswerOfTheOldAddressDoesNotReplaceTheNewOne(bool answers)
    {
        var (feed, server) = Make();
        var slow = new TaskCompletionSource<HttpResponseMessage>();
        server.Answers[Old] = () => slow.Task;
        server.Answers[New] = () => Ok("new");
        var first = feed.RefreshAsync(Old, CancellationToken.None);
        await feed.RefreshAsync(New, CancellationToken.None);

        slow.SetResult(await (answers ? Ok("old") : Broken()));
        await first;

        Assert.Equal(["new"], Titles(feed));
        Assert.Null(feed.LastError);
    }

    [Fact]
    public async Task ASlowAnswerAfterTheAddressWasClearedIsDropped()
    {
        var (feed, server) = Make();
        var slow = new TaskCompletionSource<HttpResponseMessage>();
        server.Answers[Old] = () => slow.Task;
        var first = feed.RefreshAsync(Old, CancellationToken.None);
        await feed.RefreshAsync(null, CancellationToken.None);

        slow.SetResult(await Ok("old"));
        await first;

        Assert.Empty(Titles(feed));
        Assert.False(feed.HasFeed);
    }
}

/// <summary>A save that fails leaves the controls, and what they steer, as they were.</summary>
[Collection("UiText")]
public class FailedFeatureSaveTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public void TheSwitchesGoBackAndTheListOfNamesStays() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        using var pc = new NameIndexFixture();
        pc.File("qzx.txt");
        var index = pc.Scanned();
        var folder = Directory.CreateTempSubdirectory("dockhaven-failedsave-");
        try
        {
            var path = Path.Combine(folder.FullName, "feature-settings.json");
            var preferences = new ApplicationPreferences(new DockSettingsStore(path));
            Assert.Null(preferences.Save(preferences.Current with { FileSearch = new() { OwnIndex = true } }));
            // Only what SaveFeature touches: the whole window cannot load its pictures inside the test host.
            var window = (SettingsWindow)RuntimeHelpers.GetUninitializedObject(typeof(SettingsWindow));
            var refreshes = new List<Action>();
            typeof(SettingsWindow).GetField("_preferences", Hidden)!.SetValue(window, preferences);
            typeof(SettingsWindow).GetField("_featureRefreshes", Hidden)!.SetValue(window, refreshes);
            typeof(SettingsWindow).GetField("SaveStatus", Hidden)!.SetValue(window, new TextBlock());
            var save = typeof(SettingsWindow).GetMethod("SaveFeature", Hidden)!;
            var panel = new StackPanel();
            refreshes.Add(SettingsWindow.FileSearchControls(panel, () => preferences.Current.FileSearch ?? new(),
                change => save.Invoke(window, [(Func<DockSettings, DockSettings>)(s => s with { FileSearch = change(s.FileSearch ?? new()) })]),
                () => null, () => { }, index));
            var everything = panel.Children.OfType<CheckBox>().Single(b => Equals(b.Content, UiText.Get("FileSearchEverything")));
            var own = panel.Children.OfType<CheckBox>().Single(b => Equals(b.Content, UiText.Get("FileSearchOwnSwitch")));
            var delete = panel.Children.OfType<Button>().Single(b => Equals(b.Content, UiText.Get("FileSearchOwnDelete")));
            Directory.CreateDirectory(path + ".tmp");     // nothing can be saved from here on

            everything.IsChecked = false;
            Assert.True(everything.IsChecked);            // it is still asked, so it still says so

            delete.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.True(own.IsChecked);
            Assert.NotNull(index.Thread);
            Assert.True(File.Exists(pc.Saved));
        }
        finally { folder.Delete(true); }
    });
}

/// <summary>At a session end the memo's save runs beside the rest, inside one limit.</summary>
[Collection(Timed.Name)]
public class SessionEndMemoTests
{
    [Fact]
    public void TheMemoIsSavedWhileTheDisplayGoesBackAndBothShareOneLimit()
    {
        var recorder = new VoiceRecorder();
        var file = new TaskCompletionSource<string?>();
        var saving = false;
        recorder.Began(DateTime.Now, () =>
        {
            saving = true;
            return file.Task;        // never written in time
        });
        var savingMeanwhile = false;
        var clock = Stopwatch.StartNew();

        recorder.SaveOnExit(TimeSpan.FromSeconds(2), () =>
        {
            savingMeanwhile = saving;
            Thread.Sleep(1500);      // the display going back
        });

        clock.Stop();
        file.SetResult(null);
        Assert.True(savingMeanwhile);
        Assert.InRange(clock.Elapsed.TotalSeconds, 1.9, 3);
    }
}
