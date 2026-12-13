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
    public void FinalStateFollowsTheRules(int result, bool aborted, int done, int total, bool com, TransferState expected) =>
        Assert.Equal(expected, TransferProgress.ResolveFinalState(result, aborted, done, total, com));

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
