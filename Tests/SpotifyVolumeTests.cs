using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Spotify's own volume slider, stood in for: no test reads or changes a real volume.</summary>
public sealed class SpotifyVolumeTests
{
    private sealed class FakeSlider : IVolumeRange
    {
        internal double At = 0.5;
        internal bool Ignores, Gone;
        internal ManualResetEventSlim? Hang;
        internal readonly List<double> Written = [];

        public double Minimum => 0;
        public double Maximum => 1;
        public double Step { get; init; }
        public double Value
        {
            get
            {
                Hang?.Wait();
                return Gone ? throw new InvalidOperationException("gone") : At;
            }
        }

        public void Set(double value)
        {
            lock (Written) Written.Add(value);
            if (!Ignores) At = Step > 0 ? Math.Round(value / Step) * Step : value;
        }
    }

    private sealed class Rig
    {
        internal FakeSlider? Slider = new();
        internal int Looks;
        internal readonly List<string> Log = [];
        internal readonly SpotifyVolume Volume;

        internal Rig(int limitMs = 5000) => Volume = new SpotifyVolume(() => { Looks++; return Slider; },
            TimeSpan.Zero, TimeSpan.FromMilliseconds(limitMs), Log.Add);
    }

    private static (string, double, double, bool) Range(string name, double max = 1, bool readOnly = false) => (name, 0, max, readOnly);

    [Fact]
    public void OnlyASureVolumeSliderIsTaken()
    {
        Assert.Equal(1, SpotifyVolume.Pick([Range("Change progress", 215000), Range("Change volume")]));
        Assert.Equal(1, SpotifyVolume.Pick([Range("Change progress", 215000), Range("", 1)]));
        Assert.Equal(1, SpotifyVolume.Pick([Range("Change progress"), Range("Change volume", 100)]));
        Assert.Equal(-1, SpotifyVolume.Pick([Range("a"), Range("b")]));                     // which one: not known
        Assert.Equal(-1, SpotifyVolume.Pick([Range("Change progress", 215000)]));         // would jump in the song
        Assert.Equal(-1, SpotifyVolume.Pick([Range("Crossfade", 12), Range("Zoom", 100)]));
        Assert.Equal(-1, SpotifyVolume.Pick([Range("Change volume", readOnly: true)]));
    }

    [Fact]
    public async Task AWrittenLevelCountsOnceItReadsBack()
    {
        var rig = new Rig();
        Assert.Equal(0.5f, await rig.Volume.ReadAsync());
        Assert.True(await rig.Volume.SetAsync(0.3f));
        Assert.Equal(0.3, rig.Slider!.At, 3);
        Assert.Equal(1, rig.Looks); // the slider is kept, not searched for at every call
        Assert.Empty(rig.Log);
    }

    [Fact]
    public async Task ASliderWithStepsMayRoundTheLevel()
    {
        var rig = new Rig { Slider = new() { Step = 0.1 } };
        Assert.True(await rig.Volume.SetAsync(0.33f));
        Assert.Equal(0.3, rig.Slider.At, 3);
    }

    [Fact]
    public async Task ALevelThatDoesNotReadBackFallsBackAndIsLoggedOnce()
    {
        var rig = new Rig { Slider = new() { Ignores = true } };
        Assert.False(await rig.Volume.SetAsync(0.9f));
        Assert.Null(await rig.Volume.ReadAsync());
        Assert.False(await rig.Volume.SetAsync(0.9f));
        Assert.Single(rig.Slider.Written);
        rig.Volume.Retry();
        Assert.False(await rig.Volume.SetAsync(0.9f));
        Assert.Single(rig.Log);
    }

    [Fact]
    public async Task WithoutASliderItIsNotSearchedForAgainUntilRetried()
    {
        var rig = new Rig { Slider = null };
        Assert.Null(await rig.Volume.ReadAsync());
        var looks = rig.Looks;
        Assert.Null(await rig.Volume.ReadAsync());
        Assert.Equal(looks, rig.Looks);
        rig.Slider = new();
        rig.Volume.Retry();
        Assert.Equal(0.5f, await rig.Volume.ReadAsync());
        Assert.Single(rig.Log);
    }

    [Fact]
    public async Task ASliderThatHasGoneIsLookedForAgain()
    {
        var rig = new Rig();
        await rig.Volume.ReadAsync();
        rig.Slider!.Gone = true;
        rig.Slider = new() { At = 0.8 };
        Assert.Equal(0.8f, await rig.Volume.ReadAsync());
    }

    [Fact]
    public async Task AHangingSpotifyIsGivenUpAfterTheTimeLimit()
    {
        using var hang = new ManualResetEventSlim();
        var rig = new Rig(limitMs: 100) { Slider = new() { Hang = hang } };
        Assert.Null(await rig.Volume.ReadAsync());
        rig.Volume.Retry();
        var looks = rig.Looks;
        Assert.Null(await rig.Volume.ReadAsync()); // the first call still hangs: no second one on top of it
        Assert.Equal(looks, rig.Looks);
        Assert.Single(rig.Log);
        hang.Set();
    }

    [Fact]
    public async Task MuteSetsZeroAndPutsTheLevelBack()
    {
        var rig = new Rig();
        Assert.True(await rig.Volume.ToggleMuteAsync());
        Assert.Equal(0, rig.Slider!.At);
        Assert.True(await rig.Volume.ToggleMuteAsync());
        Assert.Equal(0.5, rig.Slider.At, 3);
    }

    [Fact]
    public async Task ALevelChangedWhileMutedIsNotOverwritten()
    {
        var rig = new Rig();
        await rig.Volume.ToggleMuteAsync();
        rig.Slider!.At = 0.2; // changed in Spotify itself
        await rig.Volume.ToggleMuteAsync(); // so this mutes again
        Assert.Equal(0, rig.Slider.At);
        await rig.Volume.ToggleMuteAsync();
        Assert.Equal(0.2, rig.Slider.At, 3);

        await rig.Volume.SetAsync(0); // dragged to zero here: nothing to put back
        await rig.Volume.ToggleMuteAsync();
        Assert.Equal(0, rig.Slider.At);
    }

    // ---- One slider's tie to Spotify ----

    private static SpotifyVolumeLink Link(Rig rig, Func<bool>? held = null, Action? changed = null) =>
        new(rig.Volume, held ?? (() => false), changed ?? (() => { }), action => action());

    private static async Task Until(Func<bool> done)
    {
        for (var wait = 0; wait < 500 && !done(); wait++) await Task.Delay(10);
        Assert.True(done());
    }

    [Fact]
    public async Task AnotherPlayerNeverAsksSpotify()
    {
        var rig = new Rig();
        var link = Link(rig);
        await link.Refresh("Chrome");
        await link.Refresh(null);
        Assert.Null(link.Level);
        Assert.Equal(0, rig.Looks);
        await link.Refresh("Spotify.exe");
        Assert.Equal(0.5f, link.Level);
        await link.Refresh("Chrome");
        Assert.Null(link.Level);
    }

    [Fact]
    public async Task ADragIsSentAndAFailedOneFallsBack()
    {
        var rig = new Rig();
        var changes = 0;
        var link = Link(rig, changed: () => changes++);
        await link.Refresh("Spotify.exe");
        link.Move(0.7f);
        Assert.Equal(0.7f, link.Level);
        await Until(() => Math.Abs(rig.Slider!.At - 0.7) < 0.001);

        rig.Slider!.Ignores = true;
        link.Move(0.1f);
        await Until(() => link.Level is null);
        Assert.True(changes >= 4);
    }

    [Fact]
    public async Task TheTargetDoesNotChangeUnderThePointer()
    {
        var rig = new Rig();
        var held = true;
        var link = Link(rig, held: () => held);
        await link.Refresh("Spotify.exe");
        Assert.Null(link.Level); // the drag under way moves the system volume and stays with it
        held = false;
        await link.Refresh("Spotify.exe");
        Assert.Equal(0.5f, link.Level);
    }
}
