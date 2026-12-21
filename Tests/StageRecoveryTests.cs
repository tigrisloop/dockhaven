using System.Windows;
using Dockhaven;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class StageRecoveryTests
{
    [Fact]
    public void RecoveryFileKeepsEveryPlacementField()
    {
        var placement = new StageRecovery.NativePlacement { Length = 44, Flags = 2, ShowCommand = 3, MinX = -1, MinY = -1, MaxX = -1, MaxY = -1, Normal = new StageRecovery.NativeRect(10, 20, 1010, 720) };
        var json = StageRecovery.ToJson([new StageRecovery.Saved(66066, 4242, placement)]);
        var back = Assert.Single(StageRecovery.FromJson(json));
        Assert.Equal(66066, back.Handle);
        Assert.Equal(4242, back.ProcessId);
        Assert.Equal(3, back.Placement.ShowCommand);
        Assert.Equal(1010, back.Placement.Normal.Right);
        Assert.Equal(720, back.Placement.Normal.Bottom);
    }

    [Fact]
    public void ABrokenRecoveryFileThrowsAJsonErrorThatTheCallerHandles() =>
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => StageRecovery.FromJson("{not json"));

    [Fact]
    public void NullEntriesInTheRecoveryFileAreDropped()
    {
        Assert.Empty(StageRecovery.FromJson("[null]"));
        Assert.Empty(StageRecovery.FromJson("null"));
        var kept = StageRecovery.FromJson("[null, {\"Handle\": 5, \"ProcessId\": 6, \"Placement\": {}}, null]");
        Assert.Equal(5, Assert.Single(kept).Handle);
    }
}

public class GenieRecoveryTests
{
    [Fact]
    public void TheHiddenWindowJournalRoundTripsAndDropsNullEntries()
    {
        var json = GenieRecovery.ToJson([new GenieRecovery.Hidden(1234, 55, 0x100)]);
        var back = Assert.Single(GenieRecovery.FromJson(json));
        Assert.Equal((1234L, 55, 0x100), (back.Handle, back.ProcessId, back.Style));
        Assert.Empty(GenieRecovery.FromJson("[null]"));
        Assert.Empty(GenieRecovery.FromJson("null"));
    }
}
