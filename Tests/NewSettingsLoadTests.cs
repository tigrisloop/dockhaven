using System.IO;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>The settings added after 1.2.0's first build: safe on an old file, and lyrics start off only on a new install.</summary>
public class NewSettingsLoadTests
{
    private static (DockSettings Settings, string? Error) Load(string? json)
    {
        var path = Path.Combine(Path.GetTempPath(), "new-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            if (json is not null) File.WriteAllText(path, json);
            return new DockSettingsStore(path).Load();
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ANewInstallStartsWithLyricsOffAndNotYetAsked()
    {
        var (settings, error) = Load(null);
        Assert.Null(error);
        Assert.False(settings.ShowLyrics);
        Assert.False(settings.LyricsAsked);
    }

    [Fact]
    public void AnExistingFileKeepsItsLyricsChoiceAndIsNeverAsked()
    {
        var (on, _) = Load("""{ "Theme": "Dark" }""");
        Assert.True(on.ShowLyrics);          // the value it always had
        Assert.True(on.LyricsAsked);
        var (off, _) = Load("""{ "ShowLyrics": false }""");
        Assert.False(off.ShowLyrics);
        Assert.True(off.LyricsAsked);
    }

    [Fact]
    public void NewChoicesFallBackToTheOldLookWhenMissingOrWrong()
    {
        var (settings, error) = Load("""{ "PlayerLook": "hologram", "OpenAnimation": "teleport", "CloseAnimationStyle": 7 }""");
        // A wrong type is an invalid file (the whole file falls back, as for every setting); unknown words are cleaned.
        Assert.NotNull(error);
        var (clean, none) = Load("""{ "PlayerLook": "hologram", "OpenAnimation": "teleport" }""");
        Assert.Null(none);
        Assert.Equal("card", clean.PlayerLook);
        Assert.Equal("genie", clean.OpenAnimation);
        Assert.Equal("genie", clean.CloseAnimationStyle);
        Assert.False(clean.IslandLyric);
    }

    [Fact]
    public void AnOldGlassQualityIsKeptInTheFileButAlwaysFullGlassInUse()
    {
        var (settings, error) = Load("""{ "GlassQuality": 2 }""");
        Assert.Null(error);
        Assert.Equal(GlassLevel.Full, GlassQuality.Resolve(settings.GlassQuality, true, false, false));
    }
}
