using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection(Timed.Name)]
public class SettingsMigrationTests
{
    private static string Samples => Path.Combine(AppContext.BaseDirectory, "SettingsSamples", "1.2.0");
    private static string Scratch() => Directory.CreateDirectory(
        Path.Combine(DataFolder.Root, "migration-" + Guid.NewGuid().ToString("N"))).FullName;

    /// <summary>Settings of removed features: an old file may hold them, a saved one does not.</summary>
    private static readonly string[] Removed = ["HotCorners", "QuickNote", "ModernAppIcons", "AdvancedDock", "EnabledPlugins", "Mcp"];

    [Theory]
    [InlineData("defaults")]
    [InlineData("enabled")]
    public void ReleasedFilesKeepTheirValuesAfterLoadAndSave(string variant)
    {
        var directory = Scratch();
        var source = Path.Combine(Samples, variant);
        var preferences = Path.Combine(directory, "settings.json");
        var features = Path.Combine(directory, "feature-settings.json");
        File.Copy(Path.Combine(source, "settings.json"), preferences);
        File.Copy(Path.Combine(source, "feature-settings.json"), features);

        LoadAndSave(preferences, features);
        Assert.All(Removed, key => Assert.False(Read(features).AsObject().ContainsKey(key), key + " is still saved"));
        foreach (var name in new[] { "settings.json", "feature-settings.json" })
            AssertRetained(Read(Path.Combine(source, name)), Read(Path.Combine(directory, name)), name);

        var defaults = new DockSettings();
        var newFields = Read(features).AsObject().ExceptBy(
            Read(Path.Combine(source, "feature-settings.json")).AsObject().Select(field => field.Key),
            field => field.Key).ToArray();
        Assert.NotEmpty(newFields);
        Assert.All(newFields, field =>
        {
            var property = typeof(DockSettings).GetProperty(field.Key);
            Assert.NotNull(property);
            Assert.Null(property.GetValue(defaults));
            Assert.Null(field.Value);
        });
    }

    // 1.1.x: hand-written in the shape those versions saved (not real files of a PC), as in FixesSecurityTests and OldSettingsLoadTests.
    [Theory]
    [InlineData("1.1.7", """{ "Screen": "primary", "Edge": "Bottom", "Size": 44, "Arabic": false, "Glass": true, "AutoUpdate": false, "Pins": [ { "Name": "Notepad", "Target": "C:\\Windows\\notepad.exe" } ] }""")]
    [InlineData("1.1.8", """{ "Edge": "Left", "Size": 40, "AutoUpdate": false, "UpdateNotify": true, "NotifiedUpdate": "1.1.8", "PrayerCity": "Amarah", "PrayerCountry": "Iraq", "Hour12": true }""")]
    [InlineData("1.1.9", """{ "Edge": "Top", "Size": 36, "Genie": false, "TransferEngine": "Classic", "AzanCustom": true }""")]
    public void OlderFilesKeepTheirValuesAndNewSettingsStayAtTheirDefaults(string version, string preferencesJson)
    {
        const string featuresJson = """{ "Position": "Center", "Theme": "Dark", "Language": "English", "AnimationsEnabled": false, "SurfaceOpacity": 0.8 }""";
        var directory = Scratch();
        var preferences = Path.Combine(directory, "settings.json");
        var features = Path.Combine(directory, "feature-settings.json");
        File.WriteAllText(preferences, preferencesJson);
        File.WriteAllText(features, featuresJson);

        var settings = LoadAndSave(preferences, features);

        AssertRetained(JsonNode.Parse(preferencesJson), Read(preferences), version + " settings.json");
        AssertRetained(JsonNode.Parse(featuresJson), Read(features), version + " feature-settings.json");
        var saved = JsonNode.Parse(featuresJson)!.AsObject();
        var defaults = new DockSettings();
        foreach (var property in typeof(DockSettings).GetConstructors().Single(c => c.GetParameters().Length > 1).GetParameters())
            if (!saved.ContainsKey(property.Name!))
            {
                var member = typeof(DockSettings).GetProperty(property.Name!)!;
                Assert.True(Equals(member.GetValue(defaults), member.GetValue(settings)), $"{version}: {property.Name} is not at its default");
            }
    }

    /// <summary>What a start of the dock does with both files: read them, then write them back.</summary>
    private static DockSettings LoadAndSave(string preferences, string features)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var clock = (TimeFormat.Use12, TimeFormat.DateStyle, TimeFormat.ClockStyle, TimeFormat.ClockCity);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Preferences.Read(preferences).Save(preferences);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            (TimeFormat.Use12, TimeFormat.DateStyle, TimeFormat.ClockStyle, TimeFormat.ClockCity) = clock;
        }

        var store = new DockSettingsStore(features);
        var (settings, error) = store.Load();
        Assert.Null(error);
        Assert.Null(store.Save(settings));
        return settings;
    }

    [Fact]
    public void BackupExportedBy120RestoresFourFilesAndKeepsSafePreferences()
    {
        var directory = Scratch();
        var zip = Path.Combine(Samples, "backup-1.2.0.zip");
        Assert.Equal(4, SettingsBackup.Import(directory, zip));
        var (settings, error) = new DockSettingsStore(Path.Combine(directory, "feature-settings.json")).Load();
        Assert.Null(error);
        Assert.True(settings.QuickSearchStrip);
        Assert.True(settings.CloseAnimation);
        Assert.Equal("vinyl", settings.PlayerLook);
        Assert.Null(settings.Mars);
        Assert.Null(settings.QuickLook);
        Assert.False(settings.ShowLyrics);
        Assert.True(settings.IslandLyric);
        var prefs = Read(Path.Combine(directory, "settings.json")).AsObject();
        Assert.Equal(48, prefs["Size"]!.GetValue<int>());
        Assert.Equal("Left", prefs["Edge"]!.GetValue<string>());
        Assert.False(prefs["AutoUpdate"]!.GetValue<bool>());
        Assert.True(File.Exists(Path.Combine(directory, "desktop-widgets.json")));
        Assert.True(File.Exists(Path.Combine(directory, "launchpad.json")));
    }

    private static JsonNode Read(string path) => JsonNode.Parse(File.ReadAllText(path))!;

    private static void AssertRetained(JsonNode? expected, JsonNode? actual, string path)
    {
        if (expected is JsonObject fields)
        {
            var target = Assert.IsType<JsonObject>(actual);
            foreach (var (key, value) in fields)
            {
                if (path.EndsWith(".json") && Removed.Contains(key)) continue; // top level only
                Assert.True(target.TryGetPropertyValue(key, out var saved), $"Missing {path}.{key}");
                AssertRetained(value, saved, $"{path}.{key}");
            }
        }
        else if (expected is JsonArray items)
        {
            var target = Assert.IsType<JsonArray>(actual);
            Assert.Equal(items.Count, target.Count);
            for (var i = 0; i < items.Count; i++)
                AssertRetained(items[i], target[i], $"{path}[{i}]");
        }
        else
            Assert.True(JsonNode.DeepEquals(expected, actual), $"{path}: expected {expected}, got {actual}");
    }
}
