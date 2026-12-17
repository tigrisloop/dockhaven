using System.Windows;
using Dockhaven;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class StageLayoutTests
{
    private static readonly Int32Rect Work = new(0, 0, 1920, 1040);

    [Fact]
    public void StripIsAwayFromTheDockAndFollowsRightToLeft()
    {
        Assert.Equal(Edge.Left, StageLayout.StripEdge(Edge.Bottom, false));
        Assert.Equal(Edge.Right, StageLayout.StripEdge(Edge.Bottom, true));
        Assert.Equal(Edge.Right, StageLayout.StripEdge(Edge.Left, false));
        Assert.Equal(Edge.Left, StageLayout.StripEdge(Edge.Right, true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SlotsFitInsideTheStripAndDoNotOverlap(bool left)
    {
        var edge = left ? Edge.Left : Edge.Right;
        var (strip, stage, slots) = StageLayout.Compute(Work, edge, 6);
        Assert.Equal(6, slots.Length);
        Assert.Equal(Work.Width, strip.Width + stage.Width);
        foreach (var slot in slots)
        {
            Assert.True(slot.X >= strip.X && slot.X + slot.Width <= strip.X + strip.Width);
            Assert.True(slot.Y >= Work.Y && slot.Y + slot.Height <= Work.Y + Work.Height);
        }
        for (var i = 1; i < slots.Length; i++) Assert.True(slots[i].Y >= slots[i - 1].Y + slots[i - 1].Height);
        Assert.False(StageLayout.Contains(stage, strip.X + 1, 10));
    }

    [Fact]
    public void SlotCountIsCappedAndEmptyStripHasNoSlots()
    {
        Assert.Equal(6, StageLayout.Compute(Work, Edge.Left, 20).Slots.Length);
        Assert.Empty(StageLayout.Compute(Work, Edge.Left, 0).Slots);
    }

    [Fact]
    public void SmallScreensStillGetSlotsThatFit()
    {
        var (_, _, slots) = StageLayout.Compute(new Int32Rect(0, 0, 800, 400), Edge.Left, 6);
        Assert.All(slots, s => Assert.True(s.Y + s.Height <= 400 && s.Height >= 24));
    }

    [Fact]
    public void WindowIsCentredAndCutToTheArea()
    {
        var area = new Int32Rect(200, 0, 1000, 800);
        var centred = StageLayout.CenterIn(area, 400, 300);
        Assert.Equal(new Int32Rect(500, 250, 400, 300), centred);
        var big = StageLayout.CenterIn(area, 5000, 5000);
        Assert.True(big.Width <= area.Width && big.Height <= area.Height);
        Assert.True(big.X >= area.X && big.X + big.Width <= area.X + area.Width);
    }

    [Fact]
    public void GroupTilesSideBySide()
    {
        var tiles = StageLayout.Group(new Int32Rect(0, 0, 1200, 800), 3);
        Assert.Equal(3, tiles.Length);
        Assert.True(tiles[1].X >= tiles[0].X + tiles[0].Width);
        Assert.True(tiles[2].X + tiles[2].Width <= 1200);
        Assert.Single(StageLayout.Group(new Int32Rect(0, 0, 1200, 800), 0));
    }

    [Fact]
    public void HitTestFindsTheSlot()
    {
        var (_, _, slots) = StageLayout.Compute(Work, Edge.Left, 3);
        Assert.Equal(1, StageLayout.HitSlot(slots, slots[1].X + 3, slots[1].Y + 3));
        Assert.Equal(-1, StageLayout.HitSlot(slots, 1500, 500));
    }

    [Fact]
    public void PlanKeepsTheFrontOnStageAndCapsTheStrip()
    {
        var others = Enumerable.Range(10, 9).Select(i => (nint)i).Append(5).ToList();
        var (stage, strip, left) = StageLayout.Plan(5, others);
        Assert.Equal((nint)5, stage);
        Assert.Equal(6, strip.Length);
        Assert.Equal(3, left.Length);
        Assert.DoesNotContain((nint)5, strip);
    }

    [Fact]
    public void OffByDefault() => Assert.False(new Preferences().StageMode);
}

public class StageRecoveryTests
{
    [Fact]
    public void RecoveryFileKeepsEveryPlacementField()
    {
        var placement = new StageMode.NativePlacement { Length = 44, Flags = 2, ShowCommand = 3, MinX = -1, MinY = -1, MaxX = -1, MaxY = -1, Normal = new StageMode.NativeRect(10, 20, 1010, 720) };
        var json = StageMode.ToJson([new StageMode.Saved(66066, 4242, placement)]);
        var back = Assert.Single(StageMode.FromJson(json));
        Assert.Equal(66066, back.Handle);
        Assert.Equal(4242, back.ProcessId);
        Assert.Equal(3, back.Placement.ShowCommand);
        Assert.Equal(1010, back.Placement.Normal.Right);
        Assert.Equal(720, back.Placement.Normal.Bottom);
    }

    [Fact]
    public void ABrokenRecoveryFileThrowsAJsonErrorThatTheCallerHandles() =>
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => StageMode.FromJson("{not json"));
}
