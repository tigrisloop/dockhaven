using System.IO;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>Settings files written by 1.1.6 to 1.1.8 must load in 1.1.9 without a message and without losing a value.</summary>
public class OldSettingsLoadTests
{
    [Fact]
    public void AnOldFileWithoutTheNewFieldsLoadsWithDefaultsThatAreOff()
    {
        var path = Path.Combine(Path.GetTempPath(), "old-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """{ "Position": "Center", "Theme": "Dark", "Language": "English", "AnimationsEnabled": true, "SurfaceOpacity": 0.8 }""");
            var (settings, error) = new DockSettingsStore(path).Load();
            Assert.Null(error);
            Assert.Equal("Dark", settings.Theme.ToString());
            Assert.Equal(0.8, settings.SurfaceOpacity, 3);
            Assert.Null(settings.Mcp);
            Assert.Null(settings.AskAi);
            Assert.False(Dockhaven.Services.Ai.AskAi.Clean(settings.AskAi).Enabled);
            Assert.False(Dockhaven.Services.Mcp.McpPermissions.Clean(settings.Mcp).Enabled);
            Assert.False(settings.QuickSearchStrip);
            Assert.Equal(0, settings.LowBatteryAlert);
        }
        finally { File.Delete(path); }
    }

    /// <summary>Manual: set DOCKHAVEN_OLD_SETTINGS to a real 1.1.x feature-settings.json (any number of paths separated by ;).</summary>
    [Fact]
    public void RealOldFilesLoad()
    {
        foreach (var path in (Environment.GetEnvironmentVariable("DOCKHAVEN_OLD_SETTINGS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var (_, error) = new DockSettingsStore(path).Load();
            Assert.True(error is null, path + ": " + error);
        }
    }
}
