using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>The sleep timer on a made-up clock and player: no test pauses anything or changes a volume of this PC.</summary>
[Collection("UiText")]
public sealed class SleepTimerTests
{
    private sealed class Player : ISleepTarget
    {
        internal float Volume = 1;
        internal int Pauses, Disposed;
        internal float? VolumeAtPause;
        internal Task Pausing = Task.CompletedTask;
        public bool Followed { get; set; } = true;
        public void Fade(float share) => Volume = share;
        public void Restore() => Volume = 1;
        public Task PauseAsync()
        {
            Pauses++;
            VolumeAtPause = Volume;
            return Pausing;
        }
        public void Dispose() => Disposed++;
    }

    private sealed class Rig : IDisposable
    {
        internal DateTimeOffset Now = new(2026, 12, 30, 23, 0, 0, TimeSpan.Zero);
        internal readonly Player Player = new();
        internal Player? Followed;
        internal int Asked;
        internal readonly SleepTimer Timer;

        internal Rig()
        {
            Followed = Player;
            Timer = new SleepTimer(() => { Asked++; return Followed; }, () => Now);
        }

        internal void At(double secondsBeforeTheEnd)
        {
            Now = Timer.Ends!.Value - TimeSpan.FromSeconds(secondsBeforeTheEnd);
            Timer.Tick();
        }

        public void Dispose() => Timer.Dispose();
    }

    private static readonly TimeSpan Quarter = TimeSpan.FromMinutes(15);

    [Fact]
    public void WhenOffThereIsNoTimerAndNoPlayerIsAsked()
    {
        using var rig = new Rig();
        Assert.Null(rig.Timer.Ends);
        Assert.False(rig.Timer.Ticking);
        rig.Timer.Tick();
        rig.Timer.Cancel();
        Assert.False(rig.Timer.Ticking);
        Assert.Equal(0, rig.Asked);
    }

    [Fact]
    public void ItKeepsAnEndTimeAndLooksAgainEveryFewSeconds_SoASleptPcIsCaughtUpWith()
    {
        using var rig = new Rig();
        rig.Timer.Start(Quarter);
        Assert.Equal(rig.Now + Quarter, rig.Timer.Ends);
        Assert.Equal(Quarter, rig.Timer.Length);
        Assert.True(rig.Timer.Ticking);
        Assert.InRange(rig.Timer.Wait, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
        rig.At(32);
        Assert.Equal(TimeSpan.FromSeconds(2), rig.Timer.Wait);
        Assert.Equal(0, rig.Asked);
    }

    [Fact]
    public void ThePlayerFadesOverTheLastThirtySeconds_IsPaused_AndGetsItsVolumeBack()
    {
        using var rig = new Rig();
        rig.Timer.Start(Quarter);
        rig.At(30);
        Assert.Equal(1f, rig.Player.Volume);
        rig.At(15);
        Assert.Equal(0.5f, rig.Player.Volume, 3);
        rig.At(3);
        Assert.Equal(0.1f, rig.Player.Volume, 3);
        Assert.Equal(0, rig.Player.Pauses);
        rig.At(0);
        Assert.Equal(1, rig.Player.Pauses);
        Assert.True(rig.Player.VolumeAtPause < 0.2f); // still quiet while the pause lands
        Assert.NotNull(rig.Timer.Ends);
        rig.At(-2);
        Assert.Equal(1f, rig.Player.Volume);
        Assert.Null(rig.Timer.Ends);
        Assert.False(rig.Timer.Ticking);
        Assert.Equal(1, rig.Player.Disposed);
        Assert.Equal(1, rig.Player.Pauses);
        Assert.Equal(1, rig.Asked);
    }

    [Fact]
    public void TheVolumeWaitsForASlowPause_ButNotForEver()
    {
        using var rig = new Rig();
        rig.Player.Pausing = new TaskCompletionSource().Task;
        rig.Timer.Start(Quarter);
        rig.At(3);
        rig.At(0);
        rig.At(-3);
        Assert.True(rig.Player.Volume < 0.2f);
        rig.At(-12);
        Assert.Equal(1f, rig.Player.Volume);
        Assert.Null(rig.Timer.Ends);
    }

    [Fact]
    public void CancelAndExitPutTheVolumeBack()
    {
        using (var rig = new Rig())
        {
            rig.Timer.Start(Quarter);
            rig.At(10);
            rig.Timer.Cancel();
            Assert.Equal(1f, rig.Player.Volume);
            Assert.Equal(0, rig.Player.Pauses);
            Assert.Null(rig.Timer.Ends);
            Assert.False(rig.Timer.Ticking);
        }
        var closing = new Rig();
        closing.Timer.Start(Quarter);
        closing.At(10);
        closing.Dispose();
        Assert.Equal(1f, closing.Player.Volume);
        var paused = new Rig();
        paused.Timer.Start(Quarter);
        paused.At(3);
        paused.At(0);
        paused.Dispose();
        Assert.Equal(1f, paused.Player.Volume);
    }

    [Fact]
    public void APlayerThatClosesWhileFadingGetsItsVolumeBackAtOnce()
    {
        using var rig = new Rig();
        rig.Timer.Start(Quarter);
        rig.At(10);
        rig.Player.Followed = false;
        rig.Followed = null;
        rig.At(9);
        Assert.Equal(1f, rig.Player.Volume);
        Assert.Equal(1, rig.Player.Disposed);
        rig.At(0);
        Assert.Equal(0, rig.Player.Pauses);
        Assert.Null(rig.Timer.Ends);
    }

    [Fact]
    public void SwitchingPlayerWhileFadingGivesTheOldOneItsVolumeBackAndNeverPausesIt()
    {
        using var rig = new Rig();
        rig.Timer.Start(Quarter);
        rig.At(15);
        var other = new Player();
        rig.Player.Followed = false;
        rig.Followed = other;
        rig.At(12);
        Assert.Equal(1f, rig.Player.Volume);
        Assert.Equal(1, rig.Player.Disposed);
        Assert.Equal(0.4f, other.Volume, 3);
        rig.At(0);
        Assert.Equal(0, rig.Player.Pauses);
        Assert.Equal(1, other.Pauses);
    }

    [Fact]
    public void APcThatSleptPastTheEndPausesOnWakingWithoutFading()
    {
        using var rig = new Rig();
        rig.Timer.Start(Quarter);
        rig.At(-3600);
        Assert.Equal(1, rig.Player.Pauses);
        Assert.Equal(1f, rig.Player.VolumeAtPause);
    }

    [Fact]
    public void AClockSetBackOrANewChoiceUndoesTheFade()
    {
        using var rig = new Rig();
        rig.Timer.Start(Quarter);
        rig.At(10);
        rig.At(600);
        Assert.Equal(1f, rig.Player.Volume);
        rig.At(10);
        rig.Timer.Start(TimeSpan.FromMinutes(60));
        Assert.Equal(1f, rig.Player.Volume);
        Assert.Equal(rig.Now + TimeSpan.FromMinutes(60), rig.Timer.Ends);
    }

    [Fact]
    public void ItSaysWhenItChanges_AndShowsOneCardInTheIsland()
    {
        using var rig = new Rig();
        var board = new LiveActivities(board => SleepTimerCards.Start(board, rig.Timer));
        board.Turn(true);
        Assert.Empty(board.Cards);
        rig.Timer.Start(Quarter);
        var card = Assert.Single(board.Cards);
        Assert.Equal(rig.Timer.Ends, card.Ends);
        Assert.Equal(Quarter, card.Length);
        Assert.Single(card.Actions).Run();
        Assert.Null(rig.Timer.Ends);
        Assert.Empty(board.Cards);
        board.Turn(false);
        rig.Timer.Start(Quarter);
        Assert.Empty(board.Cards);
    }

    [Theory]
    [InlineData("Spotify.exe", @"C:\a\Spotify.exe", true)]
    [InlineData("MSEdge", @"C:\a\msedge.exe", true)]
    [InlineData("Chrome", @"C:\a\chrome.exe", true)]
    [InlineData("Chrome", @"C:\a\chromium.exe", false)]
    [InlineData("308046B0AF4A39CB", @"C:\a\firefox.exe", false)]
    [InlineData("Chrome", null, false)]
    public void ThePlayersAudioIsFoundByItsProgramName(string player, string? program, bool same) =>
        Assert.Equal(same, WindowsPlayers.SameProgram(player, program));
}
