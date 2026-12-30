using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Files;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection("UiText")]
public sealed class LiveActivitySourcesTests : IDisposable
{
    private static readonly DateTime Noon = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dockhaven-f46-");
    private readonly List<LiveActivities> _boards = [];
    private DateTimeOffset _now = new(Noon);

    public LiveActivitySourcesTests() => UiText.Current.SetLanguage(AppLanguage.English);

    public void Dispose()
    {
        foreach (var board in _boards) board.Turn(false);
        TransferList.Reset();
        _folder.Delete(true);
    }

    private LiveActivities On(params Func<LiveActivities, Action>[] sources)
    {
        var board = new LiveActivities(sources);
        _boards.Add(board);
        board.Turn(true);
        return board;
    }

    private static string Text(string key, object value) => string.Format(UiText.Get(key), value);

    // ---- The switches --------------------------------------------------------------------------

    [Fact]
    public void TheNewSwitchesAreOffInOldFilesAndAreKept()
    {
        var path = Path.Combine(_folder.FullName, "settings.json");
        File.WriteAllText(path, """{"Island":true}""");
        var store = new DockSettingsStore(path);

        var old = store.Load().Settings;
        Assert.False((old.LiveActivities ?? new()).ClaudeCode);
        Assert.False((old.LiveActivities ?? new()).Downloads);

        Assert.Null(store.Save(old with { LiveActivities = new() { ClaudeCode = true, Downloads = true } }));
        var kept = store.Load().Settings.LiveActivities!;
        Assert.True(kept.ClaudeCode);
        Assert.True(kept.Downloads);
    }

    [Fact]
    public void AWatcherExistsOnlyWhileTheIslandAndItsSwitchAreOnAndRestsUnseen()
    {
        var log = new List<string>();
        LiveActivities? given = null;
        var source = new WatchedCards("x:", board =>
        {
            given = board;
            log.Add("made");
            return (() => log.Add("watch"), () => log.Add("rest"));
        });
        var board = new LiveActivities(source.Start);
        _boards.Add(board);

        source.On = true;
        Assert.Empty(log); // the island is off
        source.On = false;
        board.Turn(true);
        Assert.Empty(log); // its switch is off

        source.On = true;
        source.On = true;
        Assert.Equal(["made", "watch"], log);
        given!.Show(new LiveActivity("x:1", "IconFile", "a", 1));
        given.Show(new LiveActivity("other", "IconFile", "b", 1));

        source.Seen = false;
        Assert.Equal(["made", "watch", "rest"], log);
        Assert.Equal(2, board.Cards.Count); // kept while unseen
        source.Seen = true;
        Assert.Equal(["made", "watch", "rest", "watch"], log);

        source.On = false;
        Assert.Equal(["made", "watch", "rest", "watch", "rest"], log);
        Assert.Equal("other", Assert.Single(board.Cards).Id); // only its own cards go

        log.Clear();
        source.Seen = false;
        source.On = true;
        Assert.Empty(log); // switched on while unseen: nothing yet
        source.Seen = true;
        Assert.Equal(["made", "watch"], log);
        board.Turn(false);
        Assert.Equal(["made", "watch", "rest"], log);
    }

    [Fact]
    public void TheIslandsSettingsDecideWhichSourcesWatch() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var (claude, downloads) = (ClaudeCards.Source.Make, DownloadCards.Source.Make);
        var island = new IslandWindow();
        try
        {
            ClaudeCards.Source.Make = DownloadCards.Source.Make = _ => (() => { }, () => { }); // no real folder is watched
            ClaudeCards.Source.Seen = DownloadCards.Source.Seen = true;
            LiveActivities.Shared.Turn(true);
            (bool, bool) Watching() => (ClaudeCards.Source.Watching, DownloadCards.Source.Watching);

            island.ApplyActivities(new LiveActivitiesSettings());
            Assert.Equal((false, false), Watching());
            island.ApplyActivities(new LiveActivitiesSettings { ClaudeCode = true });
            Assert.Equal((true, false), Watching());
            island.ApplyActivities(new LiveActivitiesSettings { Downloads = true });
            Assert.Equal((false, true), Watching());
            island.ApplyActivities(new LiveActivitiesSettings());
            Assert.Equal((false, false), Watching());
        }
        finally
        {
            island.ApplyActivities(new LiveActivitiesSettings());
            LiveActivities.Shared.Turn(false);
            (ClaudeCards.Source.Make, DownloadCards.Source.Make) = (claude, downloads);
            island.Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    // ---- Claude Code ----------------------------------------------------------------------------

    private static ClaudeActivity Session(string file, string project, string detail = "Running", bool done = false, int secondsAgo = 0) =>
        new(@"C:\somewhere\" + file + ".jsonl", project, detail, done, Noon.AddSeconds(-secondsAgo));

    [Fact]
    public void OnlySessionsAtWorkHaveACardAndTheStepIsNotPartOfTheTitle()
    {
        var board = On();

        var stale = ClaudeCards.Show(board, [Session("s1", "Alpha", "Reading", secondsAgo: 60), Session("s2", "Beta", done: true), Session("s3", "Gamma", secondsAgo: 301)], Noon);

        var card = Assert.Single(board.Cards);
        Assert.Equal("claude:s1", card.Id); // no project or folder name in what may be logged
        Assert.Equal(Text("LiveActivitiesClaude", "Alpha"), card.Title);
        Assert.Equal("Reading", card.Detail);
        Assert.Equal(TimeSpan.FromSeconds(240), stale);

        var said = new Dictionary<string, LiveActivity>();
        LiveActivities.News(said, board.Cards);
        ClaudeCards.Show(board, [Session("s1", "Alpha", "Editing a file")], Noon);
        Assert.Equal("Editing a file", Assert.Single(board.Cards).Detail);
        Assert.Empty(LiveActivities.News(said, board.Cards)); // a new step is not announced

        Assert.Null(ClaudeCards.Show(board, [Session("s1", "Alpha", done: true)], Noon));
        Assert.Empty(board.Cards);
    }

    // ---- Transfers ------------------------------------------------------------------------------

    [Fact]
    public void DockhavensOwnTransfersHaveACardWhileTheyRun() => Sta.Run(() =>
    {
        var dispatchers = TransferList.DispatcherSource;
        TransferList.DispatcherSource = () => null;
        try
        {
            TransferList.Reset();
            var early = TransferList.Begin(TransferKind.Move, [@"C:\a\one.txt"], @"C:\b\Holiday");
            var board = On(TransferCards.Start);
            Assert.Equal(Text("LiveActivitiesMoving", "Holiday"), Assert.Single(board.Cards).Title);

            var job = TransferList.Begin(TransferKind.Copy, [@"C:\a\two.txt"], @"D:\");
            TransferList.Update(job, j => { j.State = TransferState.Working; j.WorkTotal = 200; j.WorkDone = 50; });
            var card = board.Cards.Single(c => c.Id == "transfer:" + job.Id);
            Assert.Equal(Text("LiveActivitiesCopying", @"D:\"), card.Title);
            Assert.Equal(0.25, card.Progress!.Value, 3);

            var changes = 0;
            board.Changed += () => changes++;
            TransferList.Update(job, j => j.WorkDone = 50.5);
            Assert.Equal(0, changes); // less than a percent: the island is not redrawn

            TransferList.Update(job, j => j.State = TransferState.Done);
            TransferList.Update(early, j => j.State = TransferState.Canceled);
            Assert.Empty(board.Cards);

            board.Turn(false);
            board.Turn(true);
            var after = TransferList.Begin(TransferKind.Copy, [@"C:\a\three.txt"], @"C:\b");
            Assert.Single(board.Cards, c => c.Id == "transfer:" + after.Id);
        }
        finally
        {
            TransferList.DispatcherSource = dispatchers;
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    // ---- Downloads ------------------------------------------------------------------------------

    private string Write(string name, int bytes)
    {
        var path = Path.Combine(_folder.FullName, name);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    private DownloadWatcher Watcher(string? folder = null) => new(folder ?? _folder.FullName, () => _now);

    [Fact]
    public async Task OnlyAnUnfinishedFileThatGrowsIsShown()
    {
        var old = Write("old.iso.crdownload", 100);
        Write("finished.zip", 100);
        using var watcher = Watcher();
        var changes = 0;
        watcher.Changed += () => changes++;
        await watcher.Start();

        await watcher.Poll();
        Assert.Empty(watcher.Downloads); // old unfinished files do not count
        Assert.True(watcher.Polling);

        var fresh = Write("new.zip.part", 0);
        await watcher.Saw(fresh);
        await watcher.Saw(Write("notes.txt", 10));
        Write("new.zip.part", 2048);
        await watcher.Poll();
        var download = Assert.Single(watcher.Downloads);
        Assert.Equal("new.zip", download.Name);
        Assert.Equal(2048, download.Size);
        Assert.Equal(1, changes);

        Write("old.iso.crdownload", 300); // resumed
        await watcher.Poll();
        Assert.Equal(["new.zip", "old.iso"], watcher.Downloads.Select(d => d.Name).Order());

        _now += DownloadWatcher.Quiet; // nothing grows any more
        await watcher.Poll();
        Assert.Empty(watcher.Downloads);
        Assert.False(watcher.Polling); // nothing to show, nothing to poll

        Write("old.iso.crdownload", 400);
        await watcher.Saw(old);
        Assert.True(watcher.Polling);
        await watcher.Poll();
        Assert.Equal("old.iso", Assert.Single(watcher.Downloads).Name);
    }

    [Fact]
    public async Task ARenamedDownloadKeepsItsCardAndAFinishedOneLeaves()
    {
        using var watcher = Watcher();
        await watcher.Start();
        var first = Write("Unconfirmed 1.crdownload", 1);
        await watcher.Saw(first);
        Write("Unconfirmed 1.crdownload", 5);
        await watcher.Poll();
        var id = Assert.Single(watcher.Downloads).Id;

        var named = Path.Combine(_folder.FullName, "film.mp4.crdownload");
        File.Move(first, named);
        await watcher.Moved(first, named);
        var renamed = Assert.Single(watcher.Downloads);
        Assert.Equal((id, "film.mp4"), (renamed.Id, renamed.Name));

        var done = Path.Combine(_folder.FullName, "film.mp4");
        File.Move(named, done);
        await watcher.Moved(named, done);
        Assert.Empty(watcher.Downloads);

        var cancelled = Write("x.part", 1);
        await watcher.Saw(cancelled);
        Write("x.part", 2);
        await watcher.Poll();
        File.Delete(cancelled);
        await watcher.Poll();
        Assert.Empty(watcher.Downloads);
    }

    [Fact]
    public async Task ADownloadStaysWhileTheWatcherRestsAndIsBroughtUpToDateAfterwards()
    {
        using var watcher = Watcher();
        await watcher.Start();
        var one = Write("one.part", 1);
        var two = Write("two.part", 1);
        await watcher.Saw(one);
        await watcher.Saw(two);
        Write("one.part", 2);
        Write("two.part", 2);
        await watcher.Poll();

        watcher.Stop();
        Assert.False(watcher.Polling);
        File.Delete(one);
        _now += TimeSpan.FromHours(1);
        await watcher.Start();

        Assert.Equal("two", Assert.Single(watcher.Downloads).Name);
    }

    [Fact]
    public async Task AFolderThatIsMissingOrGoneIsNoProblem()
    {
        using var missing = Watcher(Path.Combine(_folder.FullName, "not-there"));
        await missing.Start();
        await missing.Poll();
        Assert.Empty(missing.Downloads);
        Assert.False(missing.Polling);

        using var none = Watcher("");
        await none.Start();
        Assert.Empty(none.Downloads);
    }

    private async Task<DownloadWatcher> Showing(string folder)
    {
        var watcher = Watcher(folder);
        await watcher.Start();
        var path = Path.Combine(folder, "a.part");
        File.WriteAllBytes(path, new byte[1]);
        await watcher.Saw(path);
        File.WriteAllBytes(path, new byte[2]);
        await watcher.Poll();
        Assert.Single(watcher.Downloads);
        return watcher;
    }

    [Fact]
    public async Task ADownloadWhoseFolderIsGoneLeaves()
    {
        var folder = _folder.CreateSubdirectory("downloads");
        using var watcher = await Showing(folder.FullName);
        var changes = 0;
        watcher.Changed += () => changes++;

        watcher.Stop();
        folder.Delete(true);
        await watcher.Start();

        Assert.Empty(watcher.Downloads);
        Assert.Equal(1, changes);
        Assert.False(watcher.Polling);
    }

    [Fact]
    public async Task LostEventsStartTheWatchingAgainOrDropWhatIsGone()
    {
        var folder = _folder.CreateSubdirectory("downloads");
        using var watcher = await Showing(folder.FullName);
        var missed = Path.Combine(folder.FullName, "missed.part"); // no event for this one
        File.WriteAllBytes(missed, new byte[1]);

        await watcher.Failed();
        File.WriteAllBytes(missed, new byte[2]);
        await watcher.Poll();
        Assert.Equal(["a", "missed"], watcher.Downloads.Select(d => d.Name).Order());

        watcher.Stop();
        folder.Delete(true);
        await watcher.Failed();
        Assert.Empty(watcher.Downloads);
    }

    [Fact]
    public void FileSizesAreNotReadOnTheWindowThread() => Sta.Run(() =>
    {
        var window = Environment.CurrentManagedThreadId;
        var readers = new System.Collections.Concurrent.ConcurrentQueue<int>();
        using var watcher = new DownloadWatcher(_folder.FullName, () => _now, path =>
        {
            readers.Enqueue(Environment.CurrentManagedThreadId);
            return new FileInfo(path) is { Exists: true } file ? file.Length : null;
        });
        Write("there.part", 1);
        watcher.Start().Wait();
        watcher.Saw(Write("new.part", 1)).Wait();
        watcher.Poll().Wait();
        watcher.Moved(Path.Combine(_folder.FullName, "unknown.tmp"), Write("renamed.part", 1)).Wait();

        Assert.True(readers.Count >= 4);
        Assert.DoesNotContain(window, readers);
        Dispatcher.CurrentDispatcher.InvokeShutdown();
    });

    [Fact]
    public void TheRealFolderEventsReachTheCard() => Sta.Run(() =>
    {
        var board = On();
        using var watcher = new DownloadWatcher(_folder.FullName);
        watcher.Changed += () => DownloadCards.Show(board, watcher.Downloads);
        var started = watcher.Start();
        started.Wait();

        var path = Path.Combine(_folder.FullName, "big.zip.crdownload");
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite))
        {
            var frame = new DispatcherFrame();
            var until = DateTime.UtcNow.AddSeconds(15);
            var write = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            write.Tick += (_, _) =>
            {
                stream.Write(new byte[4096]);
                stream.Flush();
                if (board.Cards.Count > 0 || DateTime.UtcNow > until) frame.Continue = false;
            };
            write.Start();
            Dispatcher.PushFrame(frame);
            write.Stop();
        }

        var card = Assert.Single(board.Cards);
        Assert.Equal(Text("LiveActivitiesDownload", "big.zip"), card.Title);
        Assert.StartsWith("download:", card.Id);
        Assert.DoesNotContain("big", card.Id);
        Assert.Contains("KB", card.Detail);
        Assert.Null(card.Progress); // the full size is not known
        Dispatcher.CurrentDispatcher.InvokeShutdown();
    });

    // ---- The island ------------------------------------------------------------------------------

    private static T Field<T>(object target, string name) =>
        (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;

    [Fact]
    public void WhatPlaysIsACardAndIsNotWrittenTwice() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var island = new IslandWindow();
        try
        {
            LiveActivities.Shared.Turn(true);
            var show = typeof(IslandWindow).GetMethod("ShowPlaying", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var song = Field<TextBlock>(island, "_song");
            void Play(string title, bool playing) => show.Invoke(island, [title, playing]);
            LiveActivity? Music() => LiveActivities.Shared.Cards.SingleOrDefault(c => c.Id == "music");

            Play("Song · Singer", false);
            Assert.Null(Music()); // paused and never heard here: an old video left open
            Play("Song · Singer", true);
            Assert.Equal("Song · Singer", Music()!.Title);
            Assert.Equal(Visibility.Collapsed, song.Visibility);
            Assert.Equal(Visibility.Collapsed, Field<TextBlock>(island, "_now").Visibility);
            Play("Song · Singer", false);
            Assert.NotNull(Music()); // paused: it stays
            Play("Other", false);
            Assert.Null(Music());
            Assert.Equal(Visibility.Visible, Field<TextBlock>(island, "_now").Visibility);
            Play("Other", true);
            Play("", false);
            Assert.Null(Music());
        }
        finally
        {
            island.Close();
            LiveActivities.Shared.Turn(false);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });
}
