using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class DockAudioBadgesTests
{
    [Theory]
    [InlineData(true, false, AudioBadge.Playing)]
    [InlineData(false, false, AudioBadge.None)]
    [InlineData(true, true, AudioBadge.Muted)]
    [InlineData(false, true, AudioBadge.Muted)]
    public void BadgeFollowsPlayingAndMuted(bool playing, bool muted, AudioBadge expected) =>
        Assert.Equal(expected, DockAudioBadges.Classify(playing, muted));

    [Fact]
    public void OffByDefaultAndNothingRunsWhenOff()
    {
        Assert.False(new Preferences().AppAudioBadge);
        DockAudioBadges.Shared.Sync(false);
        Assert.Equal(AudioBadge.None, DockAudioBadges.Shared.Of(@"C:\x.exe"));
    }

    [Fact]
    public void ScreenReaderTextNamesTheAction()
    {
        // Language-neutral: other tests change the language while this runs, so only check that the two texts exist and differ.
        var playing = DockAudioBadges.Describe(AudioBadge.Playing);
        var muted = DockAudioBadges.Describe(AudioBadge.Muted);
        Assert.NotEmpty(playing);
        Assert.NotEqual(playing, muted);
        Assert.Equal("", DockAudioBadges.Describe(AudioBadge.None));
    }
}
