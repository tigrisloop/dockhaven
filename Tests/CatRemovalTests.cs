using System.IO;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The dock cat was removed in 1.1.8. Settings and backups written by older versions must still load.</summary>
public class CatRemovalTests
{
    [Fact]
    public void OldFeatureSettingsWithCatValuesLoadAndKeepOtherEffects()
    {
        var path = Path.Combine(Path.GetTempPath(), "dockhaven-cat-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """{ "DockEffect": "snow,pet", "CatCoat": 2, "CatActivity": 0, "GlassQuality": 1 }""");
            var (settings, error) = new DockSettingsStore(path).Load();
            Assert.Null(error);
            Assert.Equal(1, settings.GlassQuality);
            Assert.Equal(["snow"], EffectsLayer.ReadKinds(settings.DockEffect));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AnOldPetOnlyEffectIsTreatedAsOffAndSavedAsOff()
    {
        Assert.Empty(EffectsLayer.ReadKinds("pet"));
        Assert.Equal("off", EffectsLayer.SaveKinds(EffectsLayer.ReadKinds("pet")));
        Assert.Equal("snow", EffectsLayer.SaveKinds(EffectsLayer.ReadKinds("pet,snow")));
        Assert.DoesNotContain("pet", EffectsLayer.Kinds);
    }

    [Fact]
    public void OldPreferencesWithPetStillParse()
    {
        var prefs = Preferences.Parse("""{ "Effects": "rain,pet" }""");
        Assert.NotNull(prefs);
        Assert.Equal(["rain"], EffectsLayer.ReadKinds(prefs!.Effects));
    }
}
