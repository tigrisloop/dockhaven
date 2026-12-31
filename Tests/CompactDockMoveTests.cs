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

    /// <summary>A compact user who ran the full dock before: what they set on the compact dock is what they see now.</summary>
    private ApplicationPreferences Moved(Preferences preferences, string full = "{}", string? primary = null)
    {
        File.WriteAllText(Full, full);
        var features = Features();
        Assert.True(App.MovePins(preferences, features, first: false, primary));
        return features;
    }

    [Fact]
    public void ACompactUsersPrayerPlaceReachesTheWidgets() => WithApp(() =>
    {
        var preferences = CompactUser();
        (preferences.PrayerCity, preferences.PrayerCountry) = ("Basra", "Iraq");

        var widgets = Moved(preferences, """{ "Widgets": { "PrayerCity": "Amarah", "PrayerCountry": "Iraq" } }""").Current.WidgetOptions;

        Assert.Equal(("Basra", "Iraq"), (widgets.PrayerCity, widgets.PrayerCountry));
    });

    [Theory]
    [InlineData(true, null, "Always")]
    [InlineData(false, null, "Disabled")]
    [InlineData(false, true, "Always")] // the main display's own choice goes first
    [InlineData(true, false, "Disabled")]
    public void ACompactUsersAutoHideFollows(bool general, bool? own, string expected) => WithApp(() =>
    {
        var preferences = CompactUser();
        preferences.AutoHide = general;
        if (own is not null) preferences.MonitorDocks["main"] = new(Edge.Bottom, 42, [], AutoHide: own);

        var features = Moved(preferences, """{ "AutoHide": "Smart" }""", "main");

        Assert.Equal(expected, features.Current.AutoHide.ToString());
    });

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void ACompactUsersAzanSwitchFollows(bool reminder, bool sound, bool expected) => WithApp(() =>
    {
        var preferences = CompactUser();
        (preferences.PrayerReminder, preferences.PrayerSound) = (reminder, sound);

        Assert.Equal(expected, Moved(preferences, $$"""{ "PrayerAzan": {{(expected ? "false" : "true")}} }""").Current.PrayerAzan);
    });

    [Fact]
    public void ACompactUsersGlassGenieAndEnglishFollow() => WithApp(() =>
    {
        var preferences = CompactUser();
        (preferences.Glass, preferences.Genie, preferences.Arabic) = (false, false, false);

        var now = Moved(preferences, """{ "LiveDockGlass": true, "GenieEffectEnabled": true, "Language": "Arabic" }""").Current;

        Assert.False(now.LiveDockGlass);
        Assert.False(now.GenieEffectEnabled);
        Assert.Equal(AppLanguage.English, now.Language);
    });

    [Fact]
    public void AnotherLanguageThanArabicIsKept() => WithApp(() =>
    {
        var preferences = CompactUser();
        preferences.Arabic = false;

        Assert.Equal(AppLanguage.Turkish, Moved(preferences, """{ "Language": "Turkish" }""").Current.Language);
    });

    [Theory]
    [InlineData(54, null, 1.08)]
    [InlineData(26, null, 0.8)]
    [InlineData(70, null, 1.4)]
    [InlineData(42, null, 1.5)] // never changed: the full dock keeps its own
    [InlineData(42, 64, 1.28)]  // the size picked on the dock's own menu is kept for that display only
    [InlineData(54, 32, 0.8)]
    public void ACompactUsersIconSizeFollows(int general, int? own, double expected) => WithApp(() =>
    {
        var preferences = CompactUser();
        preferences.Size = general;
        if (own is { } size) preferences.MonitorDocks["main"] = new(Edge.Bottom, size, []);

        var features = Moved(preferences, """{ "DockScale": 1.5 }""", "main");

        Assert.Equal(expected, features.Current.DockScale, 3);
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
