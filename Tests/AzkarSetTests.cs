using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class AzkarSetTests
{
    private static readonly TimeSpan Fajr = TimeSpan.FromHours(4.5), Asr = TimeSpan.FromHours(15);

    [Theory]
    [InlineData(4, 29, AzkarPeriod.Evening)]
    [InlineData(4, 30, AzkarPeriod.Morning)]
    [InlineData(12, 0, AzkarPeriod.Morning)]
    [InlineData(14, 59, AzkarPeriod.Morning)]
    [InlineData(15, 0, AzkarPeriod.Evening)]
    [InlineData(23, 59, AzkarPeriod.Evening)]
    public void FollowsFajrAndAsr(int hour, int minute, AzkarPeriod expected) =>
        Assert.Equal(expected, AzkarSet.For(new TimeSpan(hour, minute, 0), Fajr, Asr));

    [Fact]
    public void FallsBackWhenTimesUnknown()
    {
        Assert.Equal(AzkarPeriod.Morning, AzkarSet.For(TimeSpan.FromHours(9), null, null));
        Assert.Equal(AzkarPeriod.Evening, AzkarSet.For(TimeSpan.FromHours(20), null, null));
    }

    [Fact]
    public void NextWrapsAndRecoversFromBadIndex()
    {
        Assert.Equal(1, AzkarSet.Next(0, 3));
        Assert.Equal(0, AzkarSet.Next(2, 3));
        Assert.Equal(0, AzkarSet.Next(99, 3));
        Assert.Equal(0, AzkarSet.Next(0, 0));
    }

    [Fact]
    public void BundledTextsAreAllThereAndNotEmpty()
    {
        Assert.Equal(4, AzkarSet.Entries(true).Count);
        Assert.True(AzkarSet.Entries(false).Count >= 5);
        Assert.All(AzkarTexts.All, e => { Assert.False(string.IsNullOrWhiteSpace(e.Text)); Assert.DoesNotContain('\uFEFF', e.Text); });
    }

    [Fact]
    public void SunniSetHasHisnItemsAndRespectsThePeriod()
    {
        var morning = AzkarSet.ForPeriod(AzkarPeriod.Morning, false);
        var evening = AzkarSet.ForPeriod(AzkarPeriod.Evening, false);
        Assert.Equal(34, AzkarTexts.Sunni.Length);
        Assert.DoesNotContain(morning, e => e.Sect == 1 && e.When == 2);
        Assert.DoesNotContain(evening, e => e.Sect == 1 && e.When == 1);
        Assert.Contains(morning, e => e.Reference == "hisn-7");
        Assert.Contains(evening, e => e.Reference == "hisn-8");
        Assert.All(AzkarTexts.Sunni, e => Assert.False(string.IsNullOrWhiteSpace(e.Text)));
    }

    [Fact]
    public void ShiaSetIsTheTasbihOfAlZahraWithItsCounts()
    {
        var set = AzkarSet.ForPeriod(AzkarPeriod.Evening, true).Where(e => e.Sect == 2).ToList();
        Assert.Equal([34, 33, 33], set.Select(e => e.Count));
        Assert.DoesNotContain(AzkarSet.ForPeriod(AzkarPeriod.Evening, true), e => e.Sect == 1);
    }

    [Fact]
    public void QuranAzkarAreInBothSets()
    {
        Assert.Equal(4, AzkarSet.ForPeriod(AzkarPeriod.Morning, true).Count(e => e.Sect == 0));
        Assert.Equal(4, AzkarSet.ForPeriod(AzkarPeriod.Morning, false).Count(e => e.Sect == 0));
    }
}
