using System.IO;
using System.Windows.Threading;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The window is never shown; the Recycle Bin, the questions and the drive check are stand-ins.</summary>
[Collection("UiText")]
public sealed class StorageWindowTests
{
    private static void OnWindow(Action<StorageWindow, string> test)
    {
        TestApplication.Ensure();
        var root = Directory.CreateTempSubdirectory("dh-storage-ui-").FullName;
        try
        {
            Sta.Run(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                try { test(new StorageWindow { HasBin = _ => true, QueryBin = () => (0, 0) }, root); }
                finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
            });
        }
        finally { Directory.Delete(root, true); }
    }

    private static void Wait(Task task)
    {
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
        Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }

    private static OldFiles Fill(string root, params string[] names)
    {
        foreach (var name in names)
        {
            var path = Path.Combine(root, name);
            File.WriteAllText(path, name);
            File.SetCreationTimeUtc(path, DateTime.UtcNow.AddDays(-200));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-200));
        }
        return StorageScan.Old(root, TimeSpan.FromDays(90), false, DateTime.UtcNow, CancellationToken.None);
    }

    [Fact]
    public void NothingIsTickedAndWithoutAYesNothingIsDeleted() => OnWindow((window, root) =>
    {
        window.ShowDownloads(Fill(root, "a", "bb"));
        Assert.Equal(2, window.DownloadRows.Count);
        Assert.DoesNotContain(window.DownloadRows, row => row.Ticked);
        var asked = 0;
        window.Ask = (_, _) => { asked++; return false; };
        window.ToBin = _ => throw new InvalidOperationException("called");
        Wait(window.RecycleDownloadsAsync()); // nothing ticked: not even a question
        Assert.Equal(0, asked);
        window.DownloadRows[0].Ticked = true;
        Wait(window.RecycleDownloadsAsync());
        Assert.Equal(1, asked);
        Assert.Equal(2, window.DownloadRows.Count);
    });

    [Fact]
    public void OnlyTickedFilesGoAndLeaveTheList() => OnWindow((window, root) =>
    {
        window.ShowDownloads(Fill(root, "a", "bb"));
        var row = window.DownloadRows.Single(r => r.Name == "a");
        row.Ticked = true;
        window.Ask = (_, _) => true;
        var sent = new List<string>();
        window.ToBin = paths =>
        {
            sent.AddRange(paths);
            foreach (var path in paths) File.Delete(path);
            return Task.FromResult(true);
        };
        Wait(window.RecycleDownloadsAsync());
        Assert.Equal([Path.Combine(root, "a")], sent);
        Assert.Equal(["bb"], window.DownloadRows.Select(r => r.Name));
    });

    [Theory]
    [InlineData(1, "StorageMoved")]
    [InlineData(0, "StorageRemoved")] // gone, but not into the bin: Windows deleted it for good
    public void TheBinIsOnlyNamedWhenItGrew(int grows, string text) => OnWindow((window, root) =>
    {
        window.ShowDownloads(Fill(root, "a"));
        window.DownloadRows[0].Ticked = true;
        window.Ask = (_, _) => true;
        long items = 7;
        window.QueryBin = () => (0, items);
        window.ToBin = paths =>
        {
            foreach (var path in paths) File.Delete(path);
            items += grows;
            return Task.FromResult(true);
        };
        Wait(window.RecycleDownloadsAsync());
        Assert.StartsWith(UiText.Get(text).Split('{')[0], window.Status);
    });

    [Fact]
    public void TheBinIsAskedOffTheWindowThreadAndASecondClickDoesNothing() => OnWindow((window, _) =>
    {
        var ui = Environment.CurrentManagedThreadId;
        var threads = new System.Collections.Concurrent.ConcurrentQueue<int>();
        var asked = 0;
        window.QueryBin = () => { threads.Enqueue(Environment.CurrentManagedThreadId); return (100, 2); };
        window.Ask = (_, _) => { asked++; return false; };
        var first = window.EmptyAsync();
        var second = window.EmptyAsync();
        Wait(Task.WhenAll(first, second));
        Assert.Equal(1, asked);
        Assert.DoesNotContain(ui, threads);
    });

    [Fact]
    public void TheBinIsEmptiedOnlyAfterAYes() => OnWindow((window, _) =>
    {
        var emptied = 0;
        window.Empty = () => { emptied++; return Task.CompletedTask; };
        window.QueryBin = () => (100, 2);
        window.Ask = (_, _) => false;
        Wait(window.EmptyAsync());
        Assert.Equal(0, emptied);
        window.Ask = (_, _) => true;
        Wait(window.EmptyAsync());
        Assert.Equal(1, emptied);
    });
}
