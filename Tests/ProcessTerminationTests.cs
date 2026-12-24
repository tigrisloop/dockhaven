using System.Diagnostics;
using System.IO;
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
    public void EndingAProgramLeavesWhatItStartedRunning()
    {
        // Only processes of this test: a command window that starts another, like File Explorer or a terminal starting an app.
        var folder = Directory.CreateTempSubdirectory("dh-end");
        try
        {
            var started = Path.Combine(folder.FullName, "started");
            var finished = Path.Combine(folder.FullName, "finished");
            File.WriteAllText(Path.Combine(folder.FullName, "child.cmd"),
                "@echo off\r\necho x> started\r\nping -n 4 127.0.0.1 >nul\r\necho x> finished\r\n");
            File.WriteAllText(Path.Combine(folder.FullName, "parent.cmd"),
                "@echo off\r\nstart \"\" /b cmd /c .\\child.cmd\r\nping -n 20 127.0.0.1 >nul\r\n");
            using var parent = Process.Start(new ProcessStartInfo("cmd.exe", "/c .\\parent.cmd")
            { WorkingDirectory = folder.FullName, UseShellExecute = false, CreateNoWindow = true })!;
            Assert.True(SpinWait.SpinUntil(() => File.Exists(started), 20_000), "the started program never ran");

            using var handle = Process.GetProcessById(parent.Id);
            var (ended, failed) = ProcessTermination.End([handle]);

            Assert.Equal((1, 0), (ended, failed));
            Assert.True(parent.WaitForExit(10_000));
            Assert.True(SpinWait.SpinUntil(() => File.Exists(finished), 20_000), "what it had started was ended too");
        }
        finally
        {
            // The child's own command window may still be closing.
            for (var i = 0; i < 40; i++)
                try { folder.Delete(true); break; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(500); }
        }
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
