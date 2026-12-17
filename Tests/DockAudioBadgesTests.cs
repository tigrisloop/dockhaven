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
        UiText.Current.SetLanguage(Dockhaven.Models.AppLanguage.English);
        Assert.Equal("Playing sound, mute", DockAudioBadges.Describe(AudioBadge.Playing));
        Assert.Equal("Muted, unmute", DockAudioBadges.Describe(AudioBadge.Muted));
    }
}
