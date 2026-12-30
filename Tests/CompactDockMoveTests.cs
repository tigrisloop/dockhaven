using System.IO;
using System.Text.Json.Nodes;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>
/// Up to 1.2.0 the dock could run compact only ("AdvancedDock": false in settings.json) with its own pins. That mode is gone: the
/// first start of the full dock on such a file takes those pins over.
/// </summary>
[Collection("UiText")]
public sealed class CompactDockMoveTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateDirectory(Path.Combine(DataFolder.Root, "compact-" + Guid.NewGuid().ToString("N")));

    public void Dispose() => _root.Delete(true);

    private string Compact => Path.Combine(_root.FullName, "settings.json");
    private string Full => Path.Combine(_root.FullName, "feature-settings.json");

    /// <summary>The 1.2.0 sample, as someone on the compact dock had it.</summary>
    private Preferences CompactUser()
    {
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "SettingsSamples", "1.2.0", "enabled", "settings.json")))!.AsObject();
        json["AdvancedDock"] = false;
        json["ReplaceTaskbar"] = false;
        json["MonitorDocks"] = new JsonObject();
        json["Edge"] = "Right";
        json["Pins"] = JsonNode.Parse("""[ { "Name": "Notepad", "Target": "C:\\Windows\\notepad.exe" }, { "Name": "Paint", "Target": "C:\\Windows\\System32\\mspaint.exe" } ]""");
        File.WriteAllText(Compact, json.ToJsonString());
        return WithClock(() => Preferences.Read(Compact));
    }

    private static T WithClock<T>(Func<T> read)
    {
        var clock = (TimeFormat.Use12, TimeFormat.DateStyle, TimeFormat.ClockStyle, TimeFormat.ClockCity);
        try { return read(); }
        finally { (TimeFormat.Use12, TimeFormat.DateStyle, TimeFormat.ClockStyle, TimeFormat.ClockCity) = clock; }
    }

    private bool SavedHasTheKey(Preferences preferences)
    {
        WithClock(() => { preferences.Save(Compact); return 0; });
        return JsonNode.Parse(File.ReadAllText(Compact))!.AsObject().ContainsKey("AdvancedDock");
    }

    private ApplicationPreferences Features() => new(new DockSettingsStore(Full));

    private static void WithApp(Action body)
    {
        TestApplication.Ensure();
        Sta.Run(body);
    }

    [Fact]
    public void TheOldChoiceStaysInTheFileUntilThePinsHaveMoved()
    {
        var preferences = CompactUser();
        Assert.True(SavedHasTheKey(preferences)); // a save before the full dock starts must not forget it
        Assert.False(WithClock(() => Preferences.Read(Compact)).OldAdvancedDock);
    }

    [Theory]
    [InlineData("""{ "AdvancedDock": true }""")]
    [InlineData("""{ "AdvancedDock": false, "ReplaceTaskbar": true }""")] // that pair always started the full dock
    [InlineData("{}")]
    public void EveryOtherFileForgetsTheOldChoice(string json)
    {
        File.WriteAllText(Compact, json);
        var preferences = WithClock(() => Preferences.Read(Compact));
        Assert.Null(preferences.OldAdvancedDock);
        Assert.False(SavedHasTheKey(preferences));
    }

    [Fact]
    public void ACompactUsersPinsJoinTheFullDocksOwn() => WithApp(() =>
    {
        File.WriteAllText(Full, """{ "Edge": "Top", "Shortcuts": [ { "Name": "Calculator", "Target": "C:\\Windows\\System32\\calc.exe" }, { "Name": "My notepad", "Target": "c:\\windows\\NOTEPAD.EXE" } ] }""");
        var preferences = CompactUser();
        var features = Features();

        Assert.True(App.MovePins(preferences, features, first: false, primary: null));

        Assert.Equal(["Calculator", "My notepad", "Paint"], features.Current.Shortcuts!.Select(s => s.Name));
        Assert.Equal(DockEdge.Right, features.Current.Edge); // where the compact dock stood
        Assert.Equal(["Calculator", "My notepad", "Paint"], new DockSettingsStore(Full).Load().Settings.Shortcuts!.Select(s => s.Name));
        Assert.False(SavedHasTheKey(preferences));
        Assert.False(App.MovePins(preferences, features, first: false, primary: null)); // once
    });

    [Fact]
    public void AtTheFirstStartOfTheFullDockThePinsAreTakenOver() => WithApp(() =>
    {
        var preferences = CompactUser();
        var features = Features();

        Assert.True(App.MovePins(preferences, features, first: true, primary: null));

        Assert.Equal(["Notepad", "Paint"], features.Current.Shortcuts!.Select(s => s.Name));
        Assert.False(features.Current.HideDesktopIcons);
        Assert.Null(preferences.OldAdvancedDock);
    });

    [Fact]
    public void TheMainDisplaysSeparatePinsAreTheOnesItShowed() => WithApp(() =>
    {
        var preferences = CompactUser();
        preferences.MonitorDocks["main"] = new(Edge.Left, 40, [new("Own", @"C:\Windows\write.exe")]);
        var features = Features();

        Assert.True(App.MovePins(preferences, features, first: true, primary: "main"));

        Assert.Equal(["Own"], features.Current.Shortcuts!.Select(s => s.Name));
        Assert.Equal(DockEdge.Left, features.Current.Edge);
    });

    /// <summary>The docks of further displays read the effect from settings.json, and only the compact dock's Settings could change it.</summary>
    [Fact]
    public void ACompactUsersDockEffectMovesToWhereItCanBeSwitchedOff() => WithApp(() =>
    {
        File.WriteAllText(Full, "{}");
        var preferences = CompactUser();
        Assert.Equal("snow", preferences.Effects);
        var features = Features();

        Assert.True(App.MovePins(preferences, features, first: false, primary: null));

        Assert.Equal("snow", features.Current.DockEffect);
        Assert.Equal("off", preferences.Effects);
    });

    /// <summary>The full Settings writes its azan switch back to settings.json, so it must not show "on" for someone who had it off.</summary>
    [Fact]
    public void ACompactUsersAzanStaysOff() => WithApp(() =>
    {
        File.WriteAllText(Full, "{}");
        var preferences = CompactUser();
        preferences.PrayerSound = false;
        var features = Features();

        Assert.True(App.MovePins(preferences, features, first: false, primary: null));

        Assert.False(features.Current.PrayerAzan);
    });

    [Fact]
    public void AFullDockUsersPinsAreNotTouched() => WithApp(() =>
    {
        File.WriteAllText(Compact, """{ "AdvancedDock": true, "Pins": [ { "Name": "Paint", "Target": "C:\\Windows\\System32\\mspaint.exe" } ] }""");
        File.WriteAllText(Full, "{}");
        var features = Features();

        Assert.False(App.MovePins(WithClock(() => Preferences.Read(Compact)), features, first: false, primary: null));

        Assert.Null(features.Current.Shortcuts);
    });

    [Fact]
    public void WhenTheFullDockCannotSaveTheOldChoiceWaits() => WithApp(() =>
    {
        File.WriteAllText(Full, "{}");
        var preferences = CompactUser();
        ApplicationPreferences features;
        using (new FileStream(Full, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) features = Features(); // unreadable: never saved over

        Assert.False(App.MovePins(preferences, features, first: false, primary: null));

        Assert.False(preferences.OldAdvancedDock);
        Assert.Equal("{}", File.ReadAllText(Full));
    });
}
