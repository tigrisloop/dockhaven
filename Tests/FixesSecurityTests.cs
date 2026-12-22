using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Notifications;
using Dockhaven.Widgets;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The 2026-12-21 security and rules follow-up: paths from settings files, the backup scrub, banners, updates and voice memos.</summary>
public class FixesSecurityTests
{
    private const char Back = '\\';
    private static string Unc(string rest) => new string(Back, 2) + rest;

    // ---- S-01 / S-13: recent apps and every launch go through ShortcutPolicy.Allowed ----------------

    [Fact]
    public void RecentAppsNeverKeepAScriptOrANetworkProgram()
    {
        var fromFile = new[] { @"C:\x\evil.bat", Unc(@"host\share\a.exe"), "//host/share/b.exe", @"C:\ok\fine.exe", @"C:\x\run.ps1", "calc.exe" };
        Assert.Equal([@"C:\ok\fine.exe"], RecentApps.Clean(fromFile));
        Assert.Equal([@"C:\ok\fine.exe"], RecentApps.Seen(fromFile, [@"C:\y\other.cmd"]));
    }

    [Fact]
    public void RecentAppsAreCheckedBeforeTheFileIsProbed()
    {
        var probed = new List<string>();
        var shown = RecentApps.Visible([Unc(@"host\share\a.exe"), "//host/share/b.exe", @"C:\ok\fine.exe", @"C:\x\evil.bat"], new HashSet<string>(), new HashSet<string>(),
            path => { probed.Add(path); return true; });
        Assert.Equal([@"C:\ok\fine.exe"], shown);
        Assert.Equal([@"C:\ok\fine.exe"], probed);   // the network paths never reached File.Exists
    }

    [Fact]
    public void ABackupWithHostileRecentAppsIsHarmlessAfterTheLoad()
    {
        var prefs = Preferences.Parse("""{ "RecentAppsSection": true, "RecentApps": ["C:\\x\\evil.bat", "\\\\host\\share\\a.exe", "C:\\ok\\fine.exe"] }""")!;
        Assert.Equal([@"C:\ok\fine.exe"], prefs.RecentApps);
    }

    [Theory]
    [InlineData(@"C:\Tools\a.exe", true)]
    [InlineData(@"\\host\share\a.exe", false)]
    [InlineData("//host/share/a.exe", false)]
    [InlineData(@"\/host/share/a.exe", false)]
    [InlineData(@"/\host\share\a.exe", false)]
    [InlineData(@"\\?\C:\Tools\a.exe", false)]
    [InlineData(@"\\.\pipe\x", false)]
    [InlineData(@"C:\Tools\run.bat", false)]
    [InlineData("a.exe", false)]
    public void AllowedRefusesNetworkDeviceAndScriptPaths(string target, bool expected) => Assert.Equal(expected, ShortcutPolicy.Allowed(target));

    [Theory]
    [InlineData(@"\\host\share", true)]
    [InlineData("//host/share", true)]
    [InlineData(@"\/host", true)]
    [InlineData(@"\\?\C:\x", true)]
    [InlineData(@"C:\x", false)]
    [InlineData(@"C:/x/y", false)]
    [InlineData("/x", false)]
    [InlineData("", false)]
    public void NetworkPathsAreRecognisedWithEitherSlash(string path, bool network) => Assert.Equal(network, ShortcutPolicy.IsNetworkPath(path));

    [Fact]
    public void DroppingFilesOnAnAppNeedsAnAllowedProgram()
    {
        // DockItemDrop.IsApp is private: its rule is "an .exe that exists and passes the policy". A script or network path never passes the second part.
        Assert.False(ShortcutPolicy.Allowed(Path.Combine(Path.GetTempPath(), "x.exe.bat")));
        Assert.True(ShortcutPolicy.Allowed(Path.Combine(Environment.SystemDirectory, "notepad.exe")));
    }

    // ---- S-02 / F4: a declined administrator prompt is remembered per version --------------------------

    [Fact]
    public void ADeclinedUpdatePromptBlocksTheNextAutomaticTryForThatVersionOnly()
    {
        var folder = Directory.CreateTempSubdirectory("dockhaven-refused-");
        try
        {
            var offer = Version.Parse("1.2.1");
            Assert.Null(DeElevatedLauncher.ReadFailedVersion(folder.FullName));
            Assert.True(ReleaseUpdate.CanPrepare(true, InstallScope.AllUsers, offer, DeElevatedLauncher.ReadFailedVersion(folder.FullName)));

            DeElevatedLauncher.RememberRefusedVersion(folder.FullName, offer);   // setup ended before it was ready: the person said No

            var failed = DeElevatedLauncher.ReadFailedVersion(folder.FullName);
            Assert.Equal(offer, failed);
            Assert.False(ReleaseUpdate.CanPrepare(true, InstallScope.AllUsers, offer, failed));                       // the 6-hourly check stays quiet
            Assert.True(ReleaseUpdate.CanPrepare(false, InstallScope.AllUsers, offer, failed));                       // the person can still choose "Check for updates"
            Assert.True(ReleaseUpdate.CanPrepare(true, InstallScope.AllUsers, Version.Parse("1.2.2"), failed));       // a newer release is offered again
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void RememberingARefusalNeverThrowsWhenTheFolderIsUnusable()
    {
        var file = Path.Combine(Path.GetTempPath(), "dh-refused-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(file, "not a folder");
        try { DeElevatedLauncher.RememberRefusedVersion(file, Version.Parse("1.2.1")); }   // a file where the folder should be: logged, not thrown
        finally { File.Delete(file); }
    }

    [Fact]
    public void AutoUpdateKeepsASavedChoiceAndDefaultsToOnWhenTheFileNeverSaid()
    {
        Assert.False(Preferences.Parse("""{ "Size": 40, "AutoUpdate": false }""")!.AutoUpdate);
        Assert.True(Preferences.Parse("""{ "Size": 40 }""")!.AutoUpdate);                      // never said: on, as the owner asked (automatic install for every install)
        Assert.True(Preferences.Parse("""{ "Size": 40, "AutoUpdate": true }""")!.AutoUpdate);   // a saved "on" (this PC's file) stays on
    }

    // ---- S-05 / R05 / S-11: folders and images that would contact another PC ---------------------------

    [Theory]
    [InlineData(@"D:\Recordings", true)]
    [InlineData("//host/share/rec", false)]
    [InlineData(@"\\host\share\rec", false)]
    [InlineData(@"\\?\D:\rec", false)]
    [InlineData(@"\/host/rec", false)]
    [InlineData(@"rec", false)]
    [InlineData(@"\rec", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TheVoiceMemoFolderMustBeALocalFullPath(string? chosen, bool kept) => Sta.Run(() =>
    {
        var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Ses Kayıtları");
        Assert.Equal(kept ? chosen : fallback, VoiceMemoWidget.ResolveFolder(chosen));
    });

    [Fact]
    public void TheAzanRecordingMustBeLocalToo()
    {
        Assert.False(PrayerAzan.IsAcceptableCustom("//host/share/azan.mp3", 50_000));
        Assert.False(PrayerAzan.IsAcceptableCustom(Unc(@"host\share\azan.mp3"), 50_000));
        Assert.True(PrayerAzan.IsAcceptableCustom(@"C:\Sounds\azan.mp3", 50_000));
    }

    [Fact]
    public void ANotificationLogoOnAShareIsNeverProbed()
    {
        Assert.Null(NotificationFeed.LocalImage(Unc(@"host\share\logo.png")));
        Assert.Null(NotificationFeed.LocalImage("//host/share/logo.png"));
        Assert.Null(NotificationFeed.LocalImage("file://host/share/logo.png"));
        Assert.Null(NotificationFeed.LocalImage("relative.png"));
        Assert.Null(NotificationFeed.LocalImage(null));
        var real = Path.Combine(Path.GetTempPath(), "dh-logo-" + Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(real, [1]);
        try
        {
            Assert.Equal(real, NotificationFeed.LocalImage(real));
            Assert.Equal(real, NotificationFeed.LocalImage(new Uri(real).AbsoluteUri), StringComparer.OrdinalIgnoreCase);
        }
        finally { File.Delete(real); }
    }

    // ---- S-09 / R06 / R-13: hiding the widget while the microphone starts ----------------------------

    [Theory]
    [InlineData(true, (int)RecordStart.Started, true)]
    [InlineData(false, (int)RecordStart.Started, false)]
    [InlineData(true, (int)RecordStart.Failed, false)]
    [InlineData(true, (int)RecordStart.MicDenied, false)]
    public void ARecordingThatBeganAfterTheWidgetWasHiddenIsStoppedAtOnce(bool stopped, int result, bool stopNow) =>
        Sta.Run(() => Assert.Equal(stopNow, VoiceMemoWidget.StopAtOnce(stopped, (RecordStart)result)));

    // ---- S-10 / R02 / F5: compact and full dock banners follow one plan -------------------------------

    [Fact]
    public void QuietModeStopsBannersAndSoundInEveryDock()
    {
        var now = new DateTime(2026, 12, 21, 12, 0, 0);
        var on = WidgetSettings.Default with { NotificationBanners = true };
        Assert.True(QuietMode.Plan(on with { QuietMode = true }, now, fullScreen: false) is { Quiet: true, Banner: false });
        Assert.True(QuietMode.Plan(on, now, fullScreen: true) is { Quiet: true, Banner: false });
        Assert.True(QuietMode.Plan(on with { QuietSchedule = true, QuietFrom = "11:00", QuietTo = "13:00" }, now, false) is { Quiet: true, Banner: false });
        Assert.True(QuietMode.Plan(on with { QuietSchedule = true, QuietFrom = "22:00", QuietTo = "07:00" }, now, false) is { Quiet: false, Banner: true });
    }

    [Fact]
    public void BannersFollowTheStyleAndHideTextSwitches()
    {
        var now = new DateTime(2026, 12, 21, 12, 0, 0);
        var on = WidgetSettings.Default with { NotificationBanners = true };
        Assert.Equal(new QuietMode.DeliveryPlan(false, true, false, false), QuietMode.Plan(on, now, false));
        Assert.Equal(new QuietMode.DeliveryPlan(false, true, true, true), QuietMode.Plan(on with { NotificationStyle = "line", HideNotificationText = true }, now, false));
        Assert.Equal(new QuietMode.DeliveryPlan(false, true, false, false), QuietMode.Plan(on with { NotificationStyle = "weird" }, now, false));
        Assert.False(QuietMode.Plan(on with { NotificationBanners = false }, now, false).Banner);
    }

    // ---- S-06 / R12 / F8: what a shared backup carries ----------------------------------------------

    private static DirectoryInfo NewFolder() => Directory.CreateTempSubdirectory("dockhaven-backup-");

    private static string ExportAndRead(string folder, string name)
    {
        var zip = Path.Combine(folder, "b.zip");
        SettingsBackup.Export(folder, zip);
        using var archive = ZipFile.OpenRead(zip);
        using var reader = new StreamReader(archive.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }

    [Fact]
    public void ExportKeepsPrivateDataOutOfEveryFileAndKeepsTheRest()
    {
        var folder = NewFolder();
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "settings.json"), """
                { "Size": 52, "AutoUpdate": false, "RecentAppsSection": true,
                  "RecentApps": ["C:\\Users\\abbas\\AppData\\Local\\Tool\\tool.exe"], "RamadanDua": "my private dua",
                  "TrayRules": { "guid:5f2a9d3e-0000-4000-8000-000000000001": "Overflow", "path:c:\\users\\abbas\\appdata\\x.exe": "OnChange" },
                  "Pins": [ { "Name": "Notepad", "Target": "C:\\Windows\\System32\\notepad.exe" } ] }
                """);
            File.WriteAllText(Path.Combine(folder.FullName, "desktop-widgets.json"), """
                { "Items": [ { "Id": "a", "Kind": "note", "Options": { "text": "buy the secret thing", "color": "blue" } } ] }
                """);
            File.WriteAllText(Path.Combine(folder.FullName, "feature-settings.json"), """
                { "Widgets": { "Note": "private note", "CalendarFeedUrl": "https://x/private.ics", "MemoFolder": "D:\\Recordings",
                  "Todos": [ { "Text": "call the bank", "Done": false } ], "WeatherCity": "Oslo", "CupGoal": 6, "CurrencyCustom": "IQD=1310" } }
                """);

            var settings = ExportAndRead(folder.FullName, "settings.json");
            Assert.DoesNotContain("tool.exe", settings);
            Assert.DoesNotContain("private dua", settings);
            Assert.DoesNotContain("abbas", settings);
            Assert.Contains("guid:5f2a9d3e", settings);
            Assert.Contains("notepad.exe", settings);   // pins are the dock itself
            Assert.Contains("\"Size\": 52", settings);

            var desk = ExportAndRead(folder.FullName, "desktop-widgets.json");
            Assert.DoesNotContain("secret thing", desk);
            Assert.Contains("blue", desk);

            var features = ExportAndRead(folder.FullName, "feature-settings.json");
            foreach (var secret in new[] { "private note", "private.ics", "Recordings", "call the bank" }) Assert.DoesNotContain(secret, features);
            Assert.Contains("Oslo", features);
            Assert.Contains("IQD=1310", features);
            Assert.Contains("\"CupGoal\": 6", features);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void ABackupRoundTripLoadsThroughTheRealLoadersWithoutLosingAnythingPublic()
    {
        var source = NewFolder();
        var target = NewFolder();
        try
        {
            var prefs = new Preferences
            {
                Size = 50, AutoUpdate = false, RecentAppsSection = true, RamadanDua = "private", RunningIndicator = IndicatorStyle.Glow,
                RecentApps = [@"C:\Users\abbas\x\tool.exe"],
                TrayRules = new() { ["guid:5f2a9d3e-0000-4000-8000-000000000001"] = TrayRule.Overflow, ["path:c:\\users\\abbas\\x.exe"] = TrayRule.OnChange },
                Pins = [new("Notepad", Path.Combine(Environment.SystemDirectory, "notepad.exe"))]
            };
            File.WriteAllText(Path.Combine(source.FullName, "settings.json"), JsonSerializer.Serialize(prefs,
                new JsonSerializerOptions { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }));
            var widgets = WidgetSettings.Default with
            {
                Note = "private note", CalendarFeedUrl = "https://x/private.ics", MemoFolder = @"D:\Recordings", Todos = [new TodoItem("call the bank")],
                CurrencyCustom = "IQD=1310", CurrencyFrom = "EUR", QuietMode = true, QuietFrom = "21:30", HideNotificationText = true, CupGoal = 7,
                ReminderKind = "coffee", ClockLook = "mono", WeatherCity = "Oslo"
            };
            Assert.Null(new DockSettingsStore(Path.Combine(source.FullName, "feature-settings.json")).Save(new DockSettings { Widgets = widgets }));

            var zip = Path.Combine(source.FullName, "b.zip");
            Assert.Equal(2, SettingsBackup.Export(source.FullName, zip));
            Assert.Equal(2, SettingsBackup.Import(target.FullName, zip));

            var back = Preferences.Parse(File.ReadAllText(Path.Combine(target.FullName, "settings.json")))!;
            Assert.Equal(50, back.Size);
            Assert.False(back.AutoUpdate);
            Assert.Equal(IndicatorStyle.Glow, back.RunningIndicator);
            Assert.Empty(back.RecentApps);
            Assert.Equal("", back.RamadanDua);
            Assert.Equal([TrayRule.Overflow], back.TrayRules.Values);
            Assert.Equal(prefs.Pins, back.Pins);

            var (loaded, error) = new DockSettingsStore(Path.Combine(target.FullName, "feature-settings.json")).Load();
            Assert.Null(error);
            var kept = loaded.Widgets!;
            Assert.Equal(widgets with { Note = null, CalendarFeedUrl = null, MemoFolder = null, Todos = null }, kept);
        }
        finally { source.Delete(true); target.Delete(true); }
    }

    [Fact]
    public void ARestoredBackupCannotChooseTheRecordingFolderTheCalendarLinkOrANetworkIcon()
    {
        var folder = NewFolder();
        try
        {
            var zip = Path.Combine(folder.FullName, "backup.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(archive.CreateEntry("feature-settings.json").Open()))
                writer.Write("""{ "Widgets": { "MemoFolder": "//evil-host/share/rec", "CalendarFeedUrl": "https://evil.example/c.ics", "WeatherCity": "Oslo" }, "CustomIcons": { "dockhaven:start": "\\\\evil-host\\share\\a.png", "dockhaven:apps": "//evil-host/a.png", "b.exe": "\\??\\UNC\\evil-host\\a.png", "dockhaven:notifications": "pack:knotify", "C:\\app.exe": "D:\\Icons\\app.png" } }""");
            SettingsBackup.Import(folder.FullName, zip);
            var text = File.ReadAllText(Path.Combine(folder.FullName, "feature-settings.json"));
            Assert.DoesNotContain("evil", text);
            Assert.Contains("Oslo", text);
            Assert.Contains("pack:knotify", text);
            Assert.Contains("app.png", text);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void AnOldBackupWithoutAnyNewFieldStillRoundTrips()
    {
        var source = NewFolder();
        var target = NewFolder();
        try
        {
            File.WriteAllText(Path.Combine(source.FullName, "settings.json"), """{"Size":55}""");
            var zip = Path.Combine(source.FullName, "b.zip");
            Assert.Equal(1, SettingsBackup.Export(source.FullName, zip));
            Assert.Equal(1, SettingsBackup.Import(target.FullName, zip));
            Assert.Equal(55, Preferences.Parse(File.ReadAllText(Path.Combine(target.FullName, "settings.json")))!.Size);
        }
        finally { source.Delete(true); target.Delete(true); }
    }

    [Theory]
    [InlineData("settings.json", "{\"Size\":4")]
    [InlineData("feature-settings.json", "null")]
    [InlineData("launchpad.json", "{\"Items\":[")]
    public void AMalformedFileStopsTheExportAndNeverReplacesAnOlderBackup(string name, string content)
    {
        var folder = NewFolder();
        try
        {
            var zip = Path.Combine(folder.FullName, "b.zip");
            File.WriteAllText(zip, "older backup");
            File.WriteAllText(Path.Combine(folder.FullName, name), content);
            Assert.Throws<InvalidDataException>(() => SettingsBackup.Export(folder.FullName, zip));
            Assert.Equal("older backup", File.ReadAllText(zip));
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void AnUnusualButValidLaunchpadOrDesktopFileDoesNotStopTheExport()
    {
        var folder = NewFolder();
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "desktop-widgets.json"), "[1,2]");
            File.WriteAllText(Path.Combine(folder.FullName, "launchpad.json"), """{ "Items": [ { "Name": "A", "Id": "x" } ] }""");
            Assert.Equal(2, SettingsBackup.Export(folder.FullName, Path.Combine(folder.FullName, "b.zip")));
        }
        finally { folder.Delete(true); }
    }

    // ---- F10: files from older versions ------------------------------------------------------------

    [Fact]
    public void SettingsFromOlderVersionsLoadWithoutLossAndNewFeaturesStayOff()
    {
        // Hand-written samples in the shape the older versions saved (no field of 1.2.0). They are not real files from those PCs.
        var samples = new Dictionary<string, string>
        {
            ["1.1.7"] = """{ "Screen": "primary", "Edge": "Bottom", "Size": 44, "Arabic": false, "Glass": true, "AutoUpdate": false, "Pins": [ { "Name": "Notepad", "Target": "C:\\Windows\\notepad.exe" } ] }""",
            ["1.1.8"] = """{ "Edge": "Left", "Size": 40, "AutoUpdate": false, "UpdateNotify": true, "NotifiedUpdate": "1.1.8", "PrayerCity": "Amarah", "PrayerCountry": "Iraq", "Hour12": true }""",
            ["1.1.9"] = """{ "Edge": "Top", "Size": 36, "Genie": false, "TransferEngine": "Classic", "AzanCustom": true }""",
        };
        foreach (var (version, json) in samples)
        {
            var prefs = Preferences.Parse(json);
            Assert.True(prefs is not null, version);
            Assert.False(prefs!.RecentAppsSection, version);
            Assert.Empty(prefs.RecentApps);
            Assert.Equal("", prefs.RamadanDua);
            Assert.False(prefs.RamadanMode, version);
        }
        Assert.False(Preferences.Parse(samples["1.1.7"])!.AutoUpdate);   // a saved "off" stays off
        Assert.False(Preferences.Parse(samples["1.1.8"])!.AutoUpdate);
        Assert.Equal("Amarah", Preferences.Parse(samples["1.1.8"])!.PrayerCity);
        Assert.True(Preferences.Parse(samples["1.1.9"])!.AutoUpdate);   // a file that never said gets the default (on)
        Assert.Equal(36, Preferences.Parse(samples["1.1.9"])!.Size);
        Preferences.Parse("""{ "Hour12": false }""");                    // leave the process-wide clock format as it was
    }

    // ---- F15 / F16 ---------------------------------------------------------------------------------

    [Fact]
    public void AnOwnUsdRateIsIgnoredBecauseEveryOwnRateIsMeasuredInUsd()
    {
        Assert.False(CurrencyRates.CanBeOwn("USD"));
        Assert.False(CurrencyRates.CanBeOwn("usd"));
        Assert.True(CurrencyRates.CanBeOwn("IQD"));
        var table = CurrencyRates.ParseCustom("USD=2;IQD=1310");
        Assert.Equal(["IQD"], table.Keys);
        var bank = new Dictionary<string, double> { ["EUR"] = 1, ["USD"] = 1.1, ["TRY"] = 44 };
        Assert.Equal(1310, CurrencyRates.Rate(bank, table, "USD", "IQD")!.Value, 6);   // not 655
    }

    [Fact]
    public void OwnRatesConvertBetweenThemselvesAndNeedTheBankForUsd()
    {
        var own = CurrencyRates.ParseCustom("IQD=1310;LBP=89500");
        var bank = new Dictionary<string, double> { ["EUR"] = 1, ["USD"] = 1.1 };
        Assert.Equal(89500 / 1310.0, CurrencyRates.Rate(bank, own, "IQD", "LBP")!.Value, 6);
        Assert.Null(CurrencyRates.Rate(new Dictionary<string, double> { ["EUR"] = 1 }, own, "IQD", "LBP"));   // no bank USD: no rate, not a wrong one
    }

    [Fact]
    public void SavedRatesKeepTheirFetchTime()
    {
        var fetched = new DateTime(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);
        CurrencyRates.Save(new CurrencyRates.Saved(fetched, "2026-12-19", new Dictionary<string, double> { ["EUR"] = 1, ["TRY"] = 44 }));
        Assert.Equal(fetched, CurrencyRates.Load()!.FetchedUtc);
    }

    [Fact]
    public void DrinkCountsFromADamagedFileAreClampedAndCapped()
    {
        var valid = DrinkCounts.Valid(new Dictionary<string, int> { ["coffee"] = -4, ["water"] = 5000, ["tea"] = 3, [""] = 1, [new string('x', 40)] = 2 });
        Assert.Equal(0, valid["coffee"]);
        Assert.Equal(99, valid["water"]);
        Assert.Equal(3, valid["tea"]);
        Assert.Equal(3, valid.Count);
        Assert.True(DrinkCounts.Valid(Enumerable.Range(0, 50).ToDictionary(i => "d" + i, i => i)).Count <= 8);

        var day = new DateTime(2026, 12, 21, 9, 0, 0);
        File.WriteAllText(Path.Combine(DataFolder.Root, "drink-counts.json"), """{ "Date": "2026-12-21", "Counts": { "coffee": -7, "water": 5000 } }""");
        Assert.Equal(0, DrinkCounts.Get("coffee", day));
        Assert.Equal(99, DrinkCounts.Get("water", day));
        File.WriteAllText(Path.Combine(DataFolder.Root, "drink-counts.json"), """{ "Date": "2026-12-21", "Counts": null }""");
        Assert.Equal(0, DrinkCounts.Get("coffee", day));
        File.Delete(Path.Combine(DataFolder.Root, "drink-counts.json"));
    }

    // ---- R08: the settings window's first dock effect choice ---------------------------------------

    [Fact]
    public void TheDockEffectChoicesUseAKeyThatExists()
    {
        var source = File.ReadAllText(SourceFile("Settings.cs"));
        Assert.DoesNotContain("UiText.Get(\"Off\")", source);
        Assert.Contains("UiText.Get(\"DockEffectOff\")", source);
        Assert.NotEqual("DockEffectOff", UiText.Get("DockEffectOff"));   // the key resolves to a text, not to itself
    }

    private static string SourceFile(string relative)
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        return Path.Combine(root!, relative);
    }
}
