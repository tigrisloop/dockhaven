using System.Text.Json;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class ControlCenterLayoutTests
{
    private static readonly string[] All = [.. ControlCenterLayout.Known];

    [Fact]
    public void NoSavedLayoutShowsEverythingInTheDefaultOrder()
    {
        var (shown, hidden) = ControlCenterLayout.Arrange(null, All);
        Assert.Equal(All, shown);
        Assert.Empty(hidden);
    }

    [Fact]
    public void CardsThisPcDoesNotHaveAreLeftOut()
    {
        var (shown, _) = ControlCenterLayout.Arrange(null, ["volume", "keepawake", "shortcuts"]);
        Assert.Equal(["volume", "keepawake", "shortcuts"], shown);
    }

    [Fact]
    public void CleanDropsUnknownRepeatedAndPinnedHiddenNames()
    {
        var clean = ControlCenterLayout.Clean(new ControlCenterLayout(["battery", "evil", "battery", "volume"], ["shortcuts", "nope", "volume", "volume"]))!;
        Assert.Equal(["battery", "volume"], clean.Order);
        Assert.Equal(["volume"], clean.Hidden);
        Assert.Null(ControlCenterLayout.Clean(new ControlCenterLayout(["x"], ["y"])));
        Assert.Null(ControlCenterLayout.Clean(null));
    }

    [Fact]
    public void ShortcutsCannotBeHidden()
    {
        var layout = ControlCenterLayout.SetHidden(null, All, "shortcuts", true);
        var (shown, hidden) = ControlCenterLayout.Arrange(layout, All);
        Assert.Contains("shortcuts", shown);
        Assert.Empty(hidden);
    }

    [Fact]
    public void MoveSwapsWithTheNeighbourAndStopsAtTheEnds()
    {
        var down = ControlCenterLayout.Move(null, All, "volume", +1);
        Assert.Equal(["brightness", "volume", "battery"], ControlCenterLayout.Arrange(down, All).Shown.Take(3));
        var up = ControlCenterLayout.Move(down, All, "volume", -1);
        Assert.Equal(All, ControlCenterLayout.Arrange(up, All).Shown);
        var stay = ControlCenterLayout.Move(null, All, "volume", -1);
        Assert.Equal(All, ControlCenterLayout.Arrange(stay, All).Shown);
    }

    [Fact]
    public void HideAndShowAgainPutsTheCardAtTheEndOfTheVisibleOnes()
    {
        var hiddenLayout = ControlCenterLayout.SetHidden(null, All, "brightness", true);
        var (shown, hidden) = ControlCenterLayout.Arrange(hiddenLayout, All);
        Assert.DoesNotContain("brightness", shown);
        Assert.Equal(["brightness"], hidden);
        var back = ControlCenterLayout.SetHidden(hiddenLayout, All, "brightness", false);
        var (shownAgain, hiddenAgain) = ControlCenterLayout.Arrange(back, All);
        Assert.Equal("brightness", shownAgain[^1]);
        Assert.Empty(hiddenAgain);
    }

    [Fact]
    public void ACardHiddenOnAnotherPcStaysRememberedHere()
    {
        // A backup made on a laptop (hidden battery) restored on a desktop PC (no battery card) keeps the choice.
        var layout = ControlCenterLayout.SetHidden(null, All, "battery", true);
        var desktop = All.Where(key => key != "battery").ToArray();
        var moved = ControlCenterLayout.SetHidden(layout, desktop, "volume", true);
        Assert.Contains("battery", ControlCenterLayout.Clean(moved)!.Hidden!);
    }

    [Fact]
    public void OldBluetoothCardIsRemovedFromSavedLayouts()
    {
        var old = new ControlCenterLayout(["shortcuts", "volume", "devices", "battery"], ["devices"]);
        var clean = ControlCenterLayout.Clean(old)!;
        Assert.Equal(["shortcuts", "volume", "battery"], clean.Order);
        Assert.Empty(clean.Hidden!);
    }

    [Fact]
    public void LayoutSurvivesTheSettingsFile()
    {
        var layout = ControlCenterLayout.SetHidden(ControlCenterLayout.Move(null, All, "volume", +1), All, "battery", true);
        var json = JsonSerializer.Serialize(layout);
        var back = JsonSerializer.Deserialize<ControlCenterLayout>(json)!;
        Assert.Equal(ControlCenterLayout.Arrange(layout, All), ControlCenterLayout.Arrange(back, All), (a, b) => a.Shown.SequenceEqual(b.Shown) && a.Hidden.SequenceEqual(b.Hidden));
    }

    [Theory]
    [InlineData(5), InlineData(6)] // one or no radio, both radios
    public void TopTilesLeaveNoHole(int count)
    {
        var cells = Enumerable.Range(0, count).Select(i => ControlCenterLayout.Cell(i, count)).ToArray();
        var filled = cells.SelectMany(c => c.Wide ? new[] { (c.Row, 0), (c.Row, 1) } : [(c.Row, c.Column)]).ToArray();
        Assert.Equal(filled.Length, filled.Distinct().Count());
        Assert.Equal(2 * (cells.Max(c => c.Row) + 1), filled.Length);
        Assert.Equal(count % 2 == 1, cells[0].Wide);
        Assert.DoesNotContain(cells.Skip(1), c => c.Wide);
    }
}
