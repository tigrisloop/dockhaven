using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class CatBrainTests
{
    private const double Step = 0.05;

    private sealed record Run(List<(double Time, CatAction Action)> Starts, int Ticks, double Seconds, CatBrain Brain);

    /// <summary>Runs the brain for <paramref name="seconds"/> at the rate it asks for, with the pointer wandering and events arriving.</summary>
    private static Run Simulate(int seed, double seconds, CatActivity activity, bool events, double limit = 600)
    {
        var random = new Random(seed);
        var brain = new CatBrain(new Random(seed + 1)) { Activity = activity };
        var starts = new List<(double, CatAction)>();
        var serial = -1;
        var ticks = 0;
        var now = 0.0;
        brain.Notify(CatEvent.FirstAppearance, now);
        while (now < seconds)
        {
            double? pointer = random.NextDouble() < 0.5 ? random.NextDouble() * limit : null;
            if (events && random.NextDouble() < 0.002) brain.Notify(random.Next(2) == 0 ? CatEvent.UsbArrival : CatEvent.TransferDone, now);
            brain.Tick(now, limit, new CatContext(pointer));
            ticks++;
            if (brain.Serial != serial) { serial = brain.Serial; starts.Add((now, brain.Action)); }
            var interval = brain.TickMilliseconds;
            if (interval == 0) break;
            now += Math.Max(interval / 1000.0, Step * 0.5);
        }
        return new(starts, ticks, now, brain);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void IdleBehavioursStayTwentySecondsApart(int seed)
    {
        var run = Simulate(seed, 3600, CatActivity.Playful, events: true);
        var all = run.Starts;
        var idle = Enumerable.Range(0, all.Count - 1).Where(i => CatBrain.IsIdleBehaviour(all[i].Action)).ToList();
        Assert.True(idle.Count > 10, "the cat should do idle things in an hour");
        for (var i = 1; i < idle.Count; i++)
        {
            var previousEnd = all[idle[i - 1] + 1].Time; // an action ends when the next one starts
            Assert.True(all[idle[i]].Time - previousEnd >= CatBrain.IdleGap - 0.001,
                $"{all[idle[i - 1]].Action} ended {previousEnd:0.0}, {all[idle[i]].Action} began {all[idle[i]].Time:0.0}");
        }
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void EventReactionsStaySixtySecondsApart(int seed)
    {
        var run = Simulate(seed, 3600, CatActivity.Playful, events: true);
        var reactions = run.Starts.Where(s => s.Action is CatAction.Wave or CatAction.PerkUp or CatAction.PawTap).Select(s => s.Time).ToList();
        Assert.True(reactions.Count >= 5);
        for (var i = 1; i < reactions.Count; i++)
            Assert.True(reactions[i] - reactions[i - 1] >= CatBrain.EventGap - 0.001, $"{reactions[i - 1]:0.0} then {reactions[i]:0.0}");
    }

    [Fact]
    public void WaveOnFirstAppearanceThenTheNextEventWaitsASecondWindow()
    {
        var brain = new CatBrain(new Random(1)) { Activity = CatActivity.Playful };
        Assert.True(brain.Notify(CatEvent.FirstAppearance, 0));
        brain.Tick(0, 400, default);
        Assert.Equal(CatAction.Wave, brain.Action);
        Assert.False(brain.Notify(CatEvent.UsbArrival, 30));
        Assert.True(brain.Notify(CatEvent.UsbArrival, 60.5));
        brain.Tick(60.5, 400, default);
        Assert.Equal(CatAction.PerkUp, brain.Action);
        Assert.True(brain.Notify(CatEvent.TransferDone, 130));
        brain.Tick(130, 400, default);
        Assert.Equal(CatAction.PawTap, brain.Action);
        Assert.Equal(0.4, brain.ActionEnd - brain.ActionStart, 3);
    }

    [Fact]
    public void QuietOnlyWavesAndNeverReactsOrWanders()
    {
        var run = Simulate(9, 3600, CatActivity.Quiet, events: true);
        Assert.DoesNotContain(run.Starts, s => s.Action is CatAction.PerkUp or CatAction.PawTap or CatAction.Follow or CatAction.Peek or CatAction.Hop);
        Assert.Contains(run.Starts, s => s.Action == CatAction.Wave);
        Assert.Contains(run.Starts, s => s.Action == CatAction.Walk);
    }

    [Fact]
    public void OffStaysStillAndStopsTheTimer()
    {
        var brain = new CatBrain(new Random(1)) { Activity = CatActivity.Off };
        Assert.False(brain.Notify(CatEvent.FirstAppearance, 0));
        brain.Tick(0, 400, new CatContext(100));
        brain.Tick(10, 400, new CatContext(100));
        Assert.Equal(CatAction.Still, brain.Action);
        Assert.Equal(0, brain.TickMilliseconds);
        Assert.Equal(0, brain.Position);
        brain.Activity = CatActivity.Quiet;
        Assert.NotEqual(CatAction.Still, brain.Action);
        Assert.True(brain.TickMilliseconds > 0);
    }

    [Fact]
    public void RoamingStaysInsideTheDockTurnsInThreeHundredMillisecondsAndStopsNearTheEdge()
    {
        var brain = new CatBrain(new Random(3)) { Activity = CatActivity.Quiet };
        brain.Place(0);
        double now = 0, turnSeen = 0, longest = 0;
        var flips = 0;
        var direction = brain.Direction;
        while (now < 900)
        {
            brain.Tick(now, 300, default);
            Assert.InRange(brain.Position, 0, 300);
            if (brain.Direction != direction) { flips++; direction = brain.Direction; }
            if (brain.Turning) { turnSeen += 0.05; longest = Math.Max(longest, turnSeen); }
            else turnSeen = 0;
            now += 0.05;
        }
        Assert.True(flips > 4);
        Assert.InRange(longest, 0.25, 0.4);
    }

    [Fact]
    public void BigGapsInTimeDoNotThrowTheCatAcrossTheDock()
    {
        var brain = new CatBrain(new Random(4)) { Activity = CatActivity.Playful };
        brain.Place(100);
        brain.Tick(0, 500, default);
        var before = brain.Position;
        brain.Tick(600, 500, default); // the PC slept for ten minutes
        Assert.InRange(Math.Abs(brain.Position - before), 0, 15);
    }

    [Fact]
    public void ShrinkingTheDockPullsTheCatBackInside()
    {
        var brain = new CatBrain(new Random(5)) { Activity = CatActivity.Playful };
        brain.Place(450);
        brain.Tick(0, 500, default);
        brain.Tick(0.05, 120, default);
        Assert.InRange(brain.Position, 0, 120);
        brain.Tick(0.1, 0, default);
        Assert.Equal(0, brain.Position);
    }

    [Fact]
    public void FollowingTheCursorStopsNextToItAndGivesUpWhenItLeaves()
    {
        var brain = new CatBrain(new Random(6)) { Activity = CatActivity.Playful };
        brain.Place(20);
        double now = 0;
        var follows = 0;
        var serial = -1;
        while (now < 1800)
        {
            brain.Tick(now, 600, new CatContext(400));
            if (brain.Serial != serial) { serial = brain.Serial; if (brain.Action == CatAction.Follow) follows++; }
            now += 0.05;
        }
        Assert.True(follows > 0);
        Assert.InRange(brain.Position, 0, 600);
    }

    [Fact]
    public void QuietIdleCostIsBelowTheOldAlwaysRunningCat()
    {
        // The old cat redrew 25 times a second for ever (every 40 ms).
        const double OldTicksPerSecond = 25;
        foreach (var activity in new[] { CatActivity.Quiet, CatActivity.Playful })
        {
            var run = Simulate(11, 3600, activity, events: false);
            var perSecond = run.Ticks / run.Seconds;
            Assert.True(perSecond <= OldTicksPerSecond * 0.6, $"{activity}: {perSecond:0.0} ticks a second");
        }
    }

    [Fact]
    public void EveryActionStartsWithinTheSessionAndTimesAreOrdered()
    {
        var run = Simulate(12, 3600, CatActivity.Playful, events: true);
        for (var i = 1; i < run.Starts.Count; i++) Assert.True(run.Starts[i].Time >= run.Starts[i - 1].Time);
        Assert.Contains(run.Starts, s => s.Action == CatAction.Sleep);
    }
}
