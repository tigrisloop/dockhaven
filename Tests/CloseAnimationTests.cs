using System.Text.Json;
using Dockhaven.Models;
using Xunit;

namespace Dockhaven.Tests;

public class CloseAnimationTests
{
    [Fact]
    public void OffByDefaultAndAnOldSettingsFileLoadsUnchanged()
    {
        Assert.False(new DockSettings().CloseAnimation);
        var old = JsonSerializer.Deserialize<DockSettings>("{\"GenieEffectEnabled\":true}")!;
        Assert.False(old.CloseAnimation);
        Assert.True(old.GenieEffectEnabled);
    }

    [Fact]
    public void TheChoiceSurvivesTheSettingsFile()
    {
        var json = JsonSerializer.Serialize(new DockSettings() with { CloseAnimation = true });
        Assert.True(JsonSerializer.Deserialize<DockSettings>(json)!.CloseAnimation);
    }
}
