using System.IO;
using Dockhaven.DesktopWidgets;

namespace Dockhaven.Tests;

[Collection(Timed.Name)]
public sealed class DeskShelfWatchTests : IDisposable
{
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(100), Long = TimeSpan.FromSeconds(10);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dockhaven-shelfwatch-" + Guid.NewGuid().ToString("N"));
    private readonly SemaphoreSlim _told = new(0);
    private string Folder => Path.Combine(_root, "view");
    public DeskShelfWatchTests() => Directory.CreateDirectory(Folder);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private DeskShelfWatch Watch(Func<bool>? hold = null, Func<string, bool>? mayWatch = null)
    {
        var watch = new DeskShelfWatch(Folder, () => _told.Release(), hold ?? (() => false), mayWatch, Quiet);
        Assert.True(watch.Ready.Wait(Long));
        return watch;
    }

    [Fact]
    public async Task TheWatcherIsMadeOffTheCallingThread()
    {
        // Asking a slow disk must not hold the window thread.
        using var release = new ManualResetEventSlim();
        var made = Task.Run(() => new DeskShelfWatch(Folder, () => { }, () => false, _ => release.Wait(Long), Quiet));
        var returned = await Task.WhenAny(made, Task.Delay(TimeSpan.FromSeconds(3))) == made;
        release.Set();
        using var watch = await made;
        Assert.True(returned);
        await watch.Ready.WaitAsync(Long);
        Assert.True(watch.Watching);
    }

    [Fact]
    public void AWatcherThatFailsSaysSoAndStops()
    {
        using var watch = Watch();
        watch.Fail();
        Assert.True(watch.Failed);
        Assert.False(watch.Watching);
        Assert.True(_told.Wait(Long));
    }

    private void Write(string name) => File.WriteAllText(Path.Combine(Folder, name), "x");

    [Fact]
    public void ManyNewFilesAreToldTogether()
    {
        using var watch = Watch();
        Assert.True(watch.Watching);
        for (var i = 0; i < 50; i++) Write($"{i}.txt");
        Assert.True(_told.Wait(Long));
        Thread.Sleep(Quiet * 5);
        Assert.InRange(_told.CurrentCount, 0, 2);
    }

    [Fact]
    public void NothingIsToldWhileItIsHeldAndItIsToldAfterwards()
    {
        var held = true;
        using var watch = Watch(() => held);
        Write("a.txt");
        Assert.False(_told.Wait(Quiet * 5));
        held = false;
        Assert.True(_told.Wait(Long));
    }

    [Fact]
    public void ADisposedWatcherIsSilent()
    {
        var watch = Watch();
        watch.Dispose();
        Assert.False(watch.Watching);
        Write("a.txt");
        Assert.False(_told.Wait(Quiet * 5));
    }

    [Fact]
    public void AFolderThatGoesAwayIsTold()
    {
        using var watch = Watch();
        Directory.Delete(Folder, true);
        Assert.True(_told.Wait(Long));
    }

    [Fact]
    public void NoWatcherWhereItMayNotBeOrTheFolderIsNotThere()
    {
        using var refused = Watch(mayWatch: _ => false);
        Assert.False(refused.Watching);
        Directory.Delete(Folder, true);
        using var missing = Watch();
        Assert.False(missing.Watching);
    }

    [Theory]
    [InlineData(@"\\server\share\folder")]
    [InlineData("relative")]
    public void OnlyAFolderOnAFixedDiskOfThePcIsWatched(string folder) => Assert.False(DeskShelfWatch.MayWatch(folder));

    [Fact]
    public void TheDiskOfWindowsIsWatched() => Assert.True(DeskShelfWatch.MayWatch(Environment.SystemDirectory));
}
