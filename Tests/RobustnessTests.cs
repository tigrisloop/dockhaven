using System.IO;
using System.Windows;
using Dockhaven.Files;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class RobustnessTests
{
    [Fact]
    public void CatForgetsFinishedTransferIdsSoTheSetDoesNotGrowForever()
    {
        var job = new TransferProgress(TransferKind.Copy, ["a"], "b") { State = TransferState.Done };
        var before = CatOptions.SeenCount;
        Assert.True(CatOptions.ShouldReact(job));
        Assert.False(CatOptions.ShouldReact(job)); // the same finished job reacts once
        Assert.Equal(before + 1, CatOptions.SeenCount);
        CatOptions.Forget(job);
        Assert.Equal(before, CatOptions.SeenCount);
    }

    [Fact]
    public void TransferEngineHonorsTheDefaultAndKnownValues()
    {
        Assert.Equal(Preferences.DefaultTransferEngine, new Preferences().TransferEngine);
        Assert.Equal(TransferEngine.Classic, Preferences.Parse("""{ "TransferEngine": "Classic" }""")!.TransferEngine);
        Assert.Equal(TransferEngine.Auto, Preferences.Parse("""{ "TransferEngine": 0 }""")!.TransferEngine);
        Assert.Equal(TransferEngine.Auto, Preferences.Parse("""{ "TransferEngine": "auto" }""")!.TransferEngine);
        FileOperations.EngineOverride = null;
        Assert.Equal(Preferences.DefaultTransferEngine, FileOperations.Engine);
    }

    [Theory]
    [InlineData("\"Clasic\"")]
    [InlineData("99")]
    [InlineData("null")]
    [InlineData("{}")]
    public void InvalidTransferEnginePreservesSavedSettingsAndPins(string value)
    {
        var prefs = Preferences.Parse($$"""
            { "TransferEngine": {{value}}, "Size": 56, "Pins": [{ "Name": "Saved pin", "Target": "app.exe" }] }
            """)!;
        Assert.Equal(Preferences.DefaultTransferEngine, prefs.TransferEngine);
        Assert.Equal(56, prefs.Size);
        Assert.Equal(new Pin("Saved pin", "app.exe"), Assert.Single(prefs.Pins));
    }

    [Theory]
    [InlineData(false, false, true, GlassLevel.Full, true)]
    [InlineData(false, false, true, GlassLevel.Frosted, true)]
    [InlineData(false, false, true, GlassLevel.Solid, false)] // Solid stays Solid on the compact dock
    [InlineData(true, false, true, GlassLevel.Full, false)]
    [InlineData(false, true, true, GlassLevel.Full, false)]
    [InlineData(false, false, false, GlassLevel.Full, false)]
    public void CompactDockFrostFollowsEffectiveQuality(bool highContrast, bool collapsed, bool glass, GlassLevel level, bool expected) =>
        Assert.Equal(expected, DockWindow.WantsFrost(highContrast, collapsed, glass, level));

    [Theory]
    [InlineData(true, true, true, GlassLevel.Full, true)]
    [InlineData(true, true, true, GlassLevel.Frosted, true)]
    [InlineData(true, true, true, GlassLevel.Solid, false)] // the live-wallpaper branch must not overwrite Solid
    [InlineData(false, true, true, GlassLevel.Full, false)]
    [InlineData(true, false, true, GlassLevel.Full, false)]
    [InlineData(true, true, false, GlassLevel.Full, false)]
    public void FullDockWallpaperGlassUnderVideoHonoursSolid(bool video, bool glassOn, bool appBehind, GlassLevel level, bool expected) =>
        Assert.Equal(expected, MainWindow.UsesWallpaperGlassUnderVideo(video, glassOn, appBehind, level));

    [Fact]
    public void AllLettersOfAMultiPartitionDriveAreCollectedBeforeTheLookupSettles()
    {
        var settle = new DriveLetterSettle(quietPolls: 2);
        Assert.False(settle.Add(["E:"]));          // the first letter alone does not end discovery
        Assert.False(settle.Add(["E:", "F:"]));    // a second partition mounted later is picked up
        Assert.False(settle.Add(["E:", "F:"]));
        Assert.True(settle.Add(["e:"]));           // two quiet polls in a row: settled
        Assert.Equal(["E:", "F:"], settle.Letters);
        Assert.False(new DriveLetterSettle().Add([]));
    }

    [Fact]
    public void IdenticalMonitorsWithoutADevicePathAreUnidentifiable()
    {
        ConnectedDisplay Display(string? key, bool primary) => new(key, "Monitor", new Int32Rect(0, 0, 1920, 1080), primary, 0);
        var sameKey = WallpaperDisplayKey.Build(null, new EdidInfo("GSM", 0x5B09, 0)); // same model, serial 0
        var result = DisplayIdentity.WithUniqueKeys([Display(sameKey, true), Display(sameKey, false), Display("path:other", false)]);
        Assert.Null(result[0].Key);
        Assert.Null(result[1].Key);
        Assert.Equal("path:other", result[2].Key);
        // Unique keys are left alone.
        var unique = DisplayIdentity.WithUniqueKeys([Display("path:a", true), Display("path:b", false)]);
        Assert.Equal(["path:a", "path:b"], unique.Select(d => d.Key));
    }
}
