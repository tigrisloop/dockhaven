using Dockhaven.Files;
using Xunit;

namespace Dockhaven.Tests;

public class TransferProgressTests
{
    [Theory]
    [InlineData(0, false, 3, 3, true, TransferState.Done)]
    [InlineData(0, false, 3, 3, false, TransferState.Done)]
    [InlineData(0, true, 0, 3, false, TransferState.Canceled)]
    [InlineData(0, true, 0, 3, true, TransferState.Canceled)]
    [InlineData(5, false, 0, 3, false, TransferState.Failed)]
    [InlineData(5, false, 0, 3, true, TransferState.Failed)]
    [InlineData(0, false, 2, 3, true, TransferState.Partial)]
    [InlineData(5, true, 1, 3, true, TransferState.Partial)]
    [InlineData(0, false, 0, 0, false, TransferState.Failed)]
    [InlineData(0, false, 2, 3, false, TransferState.Done)]
    [InlineData(0, true, 1, 3, true, TransferState.Partial)]
    [InlineData(0, true, 1, 3, false, TransferState.Canceled)]
    [InlineData(5, true, 3, 3, true, TransferState.Canceled)]
    [InlineData(0, false, 0, 3, true, TransferState.Failed)]
    public void FinalStateFollowsTheRules(int result, bool aborted, int done, int total, bool com, TransferState expected) =>
        Assert.Equal(expected, TransferProgress.ResolveFinalState(result, aborted, done, total, com));

    [Fact]
    public void UpdateDoesNotHangWhenTheApplicationThreadHasEnded()
    {
        // Other tests create the WPF Application on a short-lived STA thread; its dispatcher is dead afterwards.
        var starter = new Thread(() => TestApplication.Ensure());
        starter.SetApartmentState(ApartmentState.STA);
        starter.Start(); starter.Join();
        TransferList.Reset();
        var work = Task.Run(() =>
        {
            var job = TransferList.Begin(TransferKind.Copy, ["a"], "d");
            TransferList.Update(job, j => j.State = TransferState.Done);
        });
        Assert.True(work.Wait(TimeSpan.FromSeconds(10)), "Update blocked on a dispatcher whose thread has ended");
    }

    [Fact]
    public void ActiveJobsAreTrackedAndLateProgressIsIgnored()
    {
        TransferList.Reset();
        var job = TransferList.Begin(TransferKind.Copy, ["a.txt", "b.txt"], @"C:\dest");
        Assert.True(TransferList.HasActiveJobs);
        TransferList.Update(job, j => j.State = TransferState.Working);
        TransferList.Update(job, j => j.State = TransferState.Done);
        Assert.False(TransferList.HasActiveJobs);
        TransferList.Update(job, j => j.State = TransferState.Working);
        Assert.Equal(TransferState.Done, job.State);
    }

    [Fact]
    public void FinishedJobsAreRemovedAfterFiveSeconds()
    {
        TransferList.Reset();
        var job = TransferList.Begin(TransferKind.Move, ["a.txt"], @"C:\dest");
        TransferList.Update(job, j => j.State = TransferState.Done);
        Assert.Equal(0, TransferList.RemoveFinished(job.EndedAt!.Value.AddSeconds(4)));
        Assert.Equal(1, TransferList.RemoveFinished(job.EndedAt!.Value.AddSeconds(5)));
        Assert.Empty(TransferList.Jobs);
    }

    [Fact]
    public void CleanupRemovesOnlyEligibleJobsAndRaisesRemovedOnce()
    {
        TransferList.Reset();
        var removed = new List<TransferProgress>();
        TransferList.Removed += removed.Add;
        try
        {
            var end = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
            var older = TransferList.Begin(TransferKind.Copy, ["a"], "d");
            var newer = TransferList.Begin(TransferKind.Move, ["b"], "d");
            var active = TransferList.Begin(TransferKind.Copy, ["c"], "d");
            TransferList.Update(older, j => { j.State = TransferState.Partial; j.EndedAt = end; });
            TransferList.Update(newer, j => { j.State = TransferState.Canceled; j.EndedAt = end.AddSeconds(1); });
            var firstCutoff = end.AddSeconds(5);

            Assert.Equal(0, TransferList.RemoveFinished(firstCutoff.AddTicks(-1)));
            Assert.Empty(removed);
            Assert.Equal(1, TransferList.RemoveFinished(firstCutoff));
            Assert.Same(older, Assert.Single(removed));
            Assert.Equal([newer, active], TransferList.Jobs);

            Assert.Equal(1, TransferList.RemoveFinished(firstCutoff.AddSeconds(1)));
            Assert.Equal(0, TransferList.RemoveFinished(firstCutoff.AddDays(1)));
            Assert.Equal([older, newer], removed);
            Assert.Same(active, Assert.Single(TransferList.Jobs));
        }
        finally
        {
            TransferList.Removed -= removed.Add;
            TransferList.Reset();
        }
    }

    [Fact]
    public async Task EmptyCopyFailsBeforeInvokingTheShell()
    {
        TransferList.Reset();
        try
        {
            var job = TransferList.Begin(TransferKind.Copy, [], @"C:\dest");
            Assert.False(await FileOperations.CopyAsync(job.Sources, job.Destination, 0, job));
            Assert.Equal(TransferState.Failed, job.State);
            Assert.NotNull(job.EndedAt);
        }
        finally { TransferList.Reset(); }
    }

    [Fact]
    public void TwoJobsEndingAtDifferentTimesKeepTheGuardUntilBothFinish()
    {
        TransferList.Reset();
        var first = TransferList.Begin(TransferKind.Copy, ["a"], "d");
        var second = TransferList.Begin(TransferKind.Copy, ["b"], "d");
        TransferList.Update(first, j => j.State = TransferState.Done);
        Assert.True(TransferList.HasActiveJobs);
        TransferList.Update(second, j => j.State = TransferState.Failed);
        Assert.False(TransferList.HasActiveJobs);
    }
}
