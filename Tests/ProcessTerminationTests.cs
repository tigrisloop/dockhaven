using System.Diagnostics;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class ProcessTerminationTests
{
    [Fact] public void NothingRunningAndNothingHiddenSaysNotRunning() => Assert.Equal(ProcessTermination.Result.NothingRunning, ProcessTermination.Classify(0, 0, 0, 0));
    [Fact] public void NothingFoundButSomeUnreadableMeansNoAccess() => Assert.Equal(ProcessTermination.Result.NoAccess, ProcessTermination.Classify(0, 2, 0, 0));
    [Fact] public void AllEndedIsDone() => Assert.Equal(ProcessTermination.Result.Ended, ProcessTermination.Classify(3, 0, 3, 0));
    [Fact] public void SomeFailedIsPartial() => Assert.Equal(ProcessTermination.Result.SomeEnded, ProcessTermination.Classify(3, 0, 2, 1));
    [Fact] public void NoneEndedIsFailure() => Assert.Equal(ProcessTermination.Result.NoneEnded, ProcessTermination.Classify(2, 0, 0, 2));

    [Fact]
    public void OnlyProblemsHaveAMessage()
    {
        Assert.Null(ProcessTermination.MessageKey(ProcessTermination.Result.Ended));
        Assert.Null(ProcessTermination.MessageKey(ProcessTermination.Result.Cancelled));
        Assert.NotNull(ProcessTermination.MessageKey(ProcessTermination.Result.NoAccess));
        Assert.NotNull(ProcessTermination.MessageKey(ProcessTermination.Result.SomeEnded));
    }

    [Fact]
    public void FindMatchesTheProgramByFullPathAndIgnoresOthers()
    {
        using var self = Process.GetCurrentProcess();
        var path = self.MainModule!.FileName;
        var (found, _) = ProcessTermination.Find(path);
        try { Assert.Contains(found, p => p.Id == self.Id); }
        finally { foreach (var process in found) process.Dispose(); }
        var (none, _) = ProcessTermination.Find(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, "not-this.exe"));
        Assert.Empty(none);
    }
}
