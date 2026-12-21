using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class VoiceRecorderTests
{
    [Fact]
    public void ClockStopsCountingWhilePaused()
    {
        var t = new DateTime(2026, 12, 20, 10, 0, 0);
        var clock = new RecordingClock();
        clock.Start(t);
        Assert.Equal(TimeSpan.FromSeconds(30), clock.Elapsed(t.AddSeconds(30)));
        clock.Pause(t.AddSeconds(30));
        Assert.Equal(TimeSpan.FromSeconds(30), clock.Elapsed(t.AddMinutes(5)));
        clock.Resume(t.AddMinutes(5));
        Assert.Equal(TimeSpan.FromSeconds(40), clock.Elapsed(t.AddMinutes(5).AddSeconds(10)));
        clock.Pause(t.AddMinutes(6));
        clock.Pause(t.AddMinutes(9)); // a second pause changes nothing
        Assert.Equal(TimeSpan.FromSeconds(30 + 60), clock.Elapsed(t.AddHours(1)));
    }

    [Theory]
    [InlineData("Meeting notes", ".m4a", "Meeting notes.m4a")]
    [InlineData("  a<b>c?  ", ".wav", "abc.wav")]
    [InlineData("name.mp3", ".m4a", "name.m4a")]
    [InlineData("..\\..\\evil", ".m4a", "evil.m4a")]
    [InlineData("   ", ".m4a", null)]
    [InlineData(null, ".wav", null)]
    public void RenameKeepsTheExtensionAndDropsUnsafeCharacters(string? typed, string extension, string? expected) =>
        Assert.Equal(expected, VoiceRecorder.SafeName(typed, extension));

    [Fact]
    public void FileNameNamesTheMoment() =>
        Assert.Equal("Kayıt 2026-12-20 09-05-03.m4a", VoiceRecorder.FileName(new DateTime(2026, 12, 20, 9, 5, 3), ".m4a", "Kayıt"));
}
