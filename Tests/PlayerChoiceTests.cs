using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Stands in for the players Windows knows.</summary>
internal sealed class FakePlayers : IMediaPlayers
{
    internal List<string>? Open = ["Spotify.exe", "Chrome"];
    internal readonly List<(string Id, uint Key)> Sent = [];
    internal Action? Changed;
    internal int Watching;

    public Task Ready() => Task.CompletedTask;
    public IReadOnlyList<string>? Ids() => Open?.ToList();
    public void Send(string id, uint key) => Sent.Add((id, key));
    public IDisposable Watch(Action changed)
    {
        Watching++;
        Changed += changed;
        return new Off(() => { Watching--; Changed -= changed; });
    }

    private sealed class Off(Action off) : IDisposable
    {
        public void Dispose() => off();
    }
}

/// <summary>The player picked by hand and the media keys, on made-up events and players.</summary>
public sealed class PlayerChoiceTests
{
    private const uint Next = 0xB0, Previous = 0xB1, Stop = 0xB2, PlayPause = 0xB3;

    private sealed class Rig : IDisposable
    {
        internal readonly FakeHooks System = new();
        internal readonly FakePlayers Players = new();
        private readonly Queue<Action> _posted = new();
        internal readonly PlayerChoice Choice;
        internal int Changes;

        internal Rig()
        {
            Choice = new PlayerChoice(Players, System.Host, _posted.Enqueue);
            Choice.Changed += () => Changes++;
        }

        internal void Run()
        {
            while (_posted.Count > 0) _posted.Dequeue()();
        }

        internal bool Press(uint key, bool up = false) => System.Key(key, up);

        public void Dispose()
        {
            Choice.Choose(null);
            System.Dispose();
        }
    }

    [Fact]
    public void OnAutomaticThereIsNoHookAndNothingIsWatched()
    {
        using var rig = new Rig();
        rig.Choice.Choose(null);
        Assert.Equal(0, rig.System.Installs);
        Assert.Equal(0, rig.Players.Watching);
        Assert.Equal(0, rig.Changes);
    }

    [Fact]
    public void TheMediaKeysGoToTheChosenPlayer_PressAndRelease()
    {
        using var rig = new Rig();
        rig.Choice.Choose("Chrome");
        foreach (var key in new[] { Next, Previous, Stop, PlayPause })
        {
            Assert.True(rig.Press(key));
            Assert.True(rig.Press(key, up: true));
        }
        Assert.Empty(rig.Players.Sent); // the hook only queues
        rig.Run();
        Assert.Equal([("Chrome", Next), ("Chrome", Previous), ("Chrome", Stop), ("Chrome", PlayPause)], rig.Players.Sent);
        Assert.False(rig.Press(0x41));
        Assert.False(rig.Press(0xAF));
    }

    [Fact]
    public void AHeldKeyThatRepeatsIsSentOnce()
    {
        using var rig = new Rig();
        rig.Choice.Choose("Chrome");
        Assert.True(rig.Press(Next));
        Assert.True(rig.Press(Next));
        Assert.True(rig.Press(Next));
        Assert.True(rig.Press(Next, up: true));
        rig.Run();
        Assert.Single(rig.Players.Sent);
        Assert.True(rig.Press(Next));
        rig.Run();
        Assert.Equal(2, rig.Players.Sent.Count);
    }

    [Fact]
    public void ItReturnsToAutomaticWhenThatPlayerCloses()
    {
        using var rig = new Rig();
        rig.Choice.Choose("Chrome");
        rig.Players.Open = ["Chrome"];
        rig.Players.Changed!();
        rig.Run();
        Assert.Equal("Chrome", rig.Choice.Chosen);
        rig.Players.Open = null; // Windows cannot say: the choice stays
        rig.Players.Changed!();
        rig.Run();
        Assert.Equal("Chrome", rig.Choice.Chosen);
        rig.Players.Open = ["Spotify.exe"];
        rig.Players.Changed!();
        rig.Run();
        Assert.Null(rig.Choice.Chosen);
        Assert.Equal(2, rig.Changes);
        Assert.Equal(0, rig.Players.Watching);
        Assert.False(rig.System.Has(FakeHooks.Keyboard));
    }

    [Fact]
    public void APlayerAlreadyGoneIsNotChosen()
    {
        using var rig = new Rig();
        rig.Choice.Choose("Gone");
        Assert.Null(rig.Choice.Chosen);
        Assert.False(rig.System.Has(FakeHooks.Keyboard));
    }

    [Fact]
    public void AReleaseStaysWithItsPressWhenTheChoiceEndsInBetween()
    {
        using var rig = new Rig();
        rig.Choice.Choose("Chrome");
        Assert.True(rig.Press(PlayPause));
        rig.Choice.Choose(null);
        Assert.True(rig.System.Has(FakeHooks.Keyboard));
        Assert.True(rig.Press(PlayPause, up: true));
        rig.Run();
        Assert.False(rig.System.Has(FakeHooks.Keyboard));
    }

    [Fact]
    public void APressThatWentToWindowsKeepsItsRelease()
    {
        using var rig = new Rig();
        rig.Choice.Choose("Chrome");
        Assert.True(rig.Press(PlayPause)); // its release is lost (the lock screen)
        rig.Choice.Choose(null);
        Assert.False(rig.Press(PlayPause));
        Assert.False(rig.Press(PlayPause, up: true));
        rig.Run();
        Assert.False(rig.System.Has(FakeHooks.Keyboard));
    }

    private sealed record Session(string Id, bool Playing, int Active);

    private static Session? Pick(Session? current, string? chosen, string? lastPlayed, params Session[] all) =>
        MediaSessions.Pick(current, all, chosen, lastPlayed, s => s.Id, s => s.Playing, s => DateTimeOffset.UnixEpoch.AddSeconds(s.Active));

    [Fact]
    public void TheChoiceComesBeforeWhatPlays_AndWithoutItTheOldOrderHolds()
    {
        Session idle = new("a", false, 2), playing = new("b", true, 1), old = new("c", false, 3);
        Assert.Same(idle, Pick(playing, "a", null, idle, playing, old));
        Assert.Same(playing, Pick(idle, "gone", null, idle, playing, old));
        Assert.Same(playing, Pick(idle, null, "c", idle, playing, old));
        Assert.Same(idle, Pick(null, null, "a", idle, old));
        Assert.Same(old, Pick(null, null, null, idle, old));
        var second = new Session("a", true, 0); // two sessions of one app: the one that plays
        Assert.Same(second, Pick(null, "a", null, idle, second));
        Assert.Null(Pick(null, "a", null));
    }
}
