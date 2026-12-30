using System.IO;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;

namespace Dockhaven.Tests;

/// <summary>The sleep timer's volume and its note on disk, on made-up audio sessions: no volume of this PC is read or set.</summary>
public sealed class SleepVolumesTests : IDisposable
{
    private sealed class Volume(float level) : AudioSessions.ISimpleAudioVolume
    {
        internal float Level = level;
        internal Action? Setting;
        public int SetMasterVolume(float value, ref Guid context) { Setting?.Invoke(); Level = value; return 0; }
        public int GetMasterVolume(out float value) { value = Level; return 0; }
        public int SetMute(bool mute, ref Guid context) => 0;
        public int GetMute(out bool mute) { mute = false; return 0; }
    }

    private readonly string _folder = Directory.CreateTempSubdirectory("dockhaven-sleep-").FullName;
    private readonly List<PlayerVolume> _open = [];
    private readonly Volume _one = new(0.8f), _two = new(0.5f);
    private string Note => Path.Combine(_folder, "sleep-volume.json");

    public SleepVolumesTests() => _open.Add(new("chrome.exe", _one));

    public void Dispose() => Directory.Delete(_folder, true);

    /// <summary>One run of Dockhaven: a new one knows only what is on disk.</summary>
    private SleepVolumes Run() => new(Note, player => new PlayerAudio(player == "Chrome" ? [.. _open] : [], null));

    /// <summary>A fade a crash or a kill cut short: Windows keeps the low volume.</summary>
    private void Crash()
    {
        var run = Run();
        run.Open("Chrome").Set(0.1f);
    }

    [Fact]
    public void TheWayBackIsNotedBeforeTheFirstStepAndForgottenAfterRestoring()
    {
        var noted = false;
        _one.Setting = () => noted |= File.Exists(Note);
        var fade = Run().Open("Chrome");
        fade.Set(0.5f);
        Assert.True(noted);
        Assert.Equal(0.4f, _one.Level, 3);
        fade.Set(0);
        fade.Restore(playerOpen: true);
        Assert.Equal(0.8f, _one.Level, 3);
        Assert.False(File.Exists(Note));
    }

    [Fact]
    public void AVolumeThePersonChangedIsNeitherFadedNorPutBack()
    {
        _open.Add(new("other.exe", _two));
        var fade = Run().Open("Chrome");
        fade.Set(0.5f);
        _one.Level = 0.9f;
        fade.Set(0.4f);
        Assert.Equal(0.9f, _one.Level, 3);
        Assert.Equal(0.2f, _two.Level, 3); // the untouched one goes on
        _two.Level = 0.3f; // changed after the last step
        fade.Restore(playerOpen: true);
        Assert.Equal(0.9f, _one.Level, 3);
        Assert.Equal(0.3f, _two.Level, 3);
        Assert.False(File.Exists(Note));
    }

    [Fact]
    public void SessionsThatShareOneVolumeStillFadeAndComeBack()
    {
        _open.Add(new("chrome.exe", _one));
        var fade = Run().Open("Chrome");
        fade.Set(0.5f);
        fade.Set(0.25f);
        Assert.Equal(0.2f, _one.Level, 3);
        fade.Restore(playerOpen: true);
        Assert.Equal(0.8f, _one.Level, 3);
    }

    [Fact]
    public void TheNextStartPutsTheVolumeBackAfterACrash()
    {
        Crash();
        var next = Run();
        next.RecoverAfterCrash();
        Assert.Equal(0.8f, _one.Level, 3);
        Assert.False(File.Exists(Note));
        Assert.False(next.Waiting);
    }

    [Fact]
    public void APlayerThatIsNotOpenYetIsWaitedFor()
    {
        Crash();
        _open.Clear();
        var next = Run();
        next.RecoverAfterCrash();
        Assert.True(next.Waiting);
        Assert.True(File.Exists(Note));
        _open.Add(new("chrome.exe", _one));
        next.Recover();
        Assert.Equal(0.8f, _one.Level, 3);
        Assert.False(next.Waiting);
        Assert.False(File.Exists(Note));
    }

    [Fact]
    public void RecoveryLeavesALouderVolumeAlone()
    {
        Crash();
        _one.Level = 1;
        Run().RecoverAfterCrash();
        Assert.Equal(1f, _one.Level);
        Assert.False(File.Exists(Note));
    }

    [Fact]
    public void RecoveryKeepsItsHandsOffAFadeThatIsRunning()
    {
        var run = Run();
        using var fade = run.Open("Chrome");
        fade.Set(0.5f);
        run.Recover();
        Assert.Equal(0.4f, _one.Level, 3);
        Assert.True(File.Exists(Note));
    }

    [Fact]
    public void APlayerThatClosedWhileFadingKeepsItsNoteForNextTime()
    {
        var run = Run();
        var fade = run.Open("Chrome");
        fade.Set(0.1f);
        fade.Restore(playerOpen: false);
        fade.Dispose();
        Assert.Equal(0.8f, _one.Level, 3);
        Assert.True(File.Exists(Note));
        Assert.True(run.Waiting);
        run.Recover();
        Assert.False(File.Exists(Note));
        Assert.False(run.Waiting);
    }

    [Fact]
    public void ANewFadeAfterACrashStartsFromTheTrueVolume()
    {
        Crash();
        var fade = Run().Open("Chrome");
        fade.Set(0.5f);
        Assert.Equal(0.4f, _one.Level, 3);
        fade.Restore(playerOpen: true);
        Assert.Equal(0.8f, _one.Level, 3);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{\"Chrome\":null}")]
    public void ABrokenNoteIsIgnored(string text)
    {
        File.WriteAllText(Note, text);
        var run = Run();
        run.RecoverAfterCrash();
        Assert.False(run.Waiting);
        Assert.Equal(0.8f, _one.Level, 3);
    }
}
