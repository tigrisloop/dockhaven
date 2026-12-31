using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;
using static Dockhaven.Tests.CaptureMarksTests;

namespace Dockhaven.Tests;

/// <summary>Screenshot history on made-up pictures, in a folder of the test's own, with a stand-in for the text reader.</summary>
public sealed class CaptureHistoryTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("dockhaven-f32-").FullName;
    private string Folder => Path.Combine(_root, "capture-history");
    private bool _on = true;
    private string? _text = "Invoice 4471 from the harbour\nفاتورة الميناء";
    private DateTime _now = new(2026, 12, 30, 10, 0, 0);

    public void Dispose() => Directory.Delete(_root, true);

    private CaptureHistory New(int maxCount = 100, long maxBytes = 1_000_000, Func<BitmapSource, string?>? read = null) =>
        new(() => Folder, () => _on, read ?? (_ => _text), () => _now = _now.AddSeconds(1), maxCount, maxBytes);

    private static BitmapSource Small() => Picture(40, 30, (x, y) => x < 20 ? Colors.Black : Colors.White);

    private string[] Pictures() => Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*.png") : [];

    [Fact]
    public void AKeptCaptureIsReadAndFoundByItsWords() => Sta.Run(() =>
    {
        var history = New();
        var id = history.Keep(Small(), null);
        history.Wait();

        Assert.Equal(id, Assert.Single(Pictures().Select(Path.GetFileName)));
        Assert.Equal(id, Assert.Single(history.Find("HARBOUR invoice")).Id);
        Assert.Equal(id, Assert.Single(history.Find("الميناء")).Id);
        Assert.Empty(history.Find("harbour receipt"));
        Assert.Empty(history.Find(" "));
        Assert.Equal(id, Assert.Single(New().Find("4471")).Id); // from the file, after a restart
    });

    [Fact]
    public void NewestComesFirst() => Sta.Run(() =>
    {
        var history = New();
        var first = history.Keep(Small(), null);
        var second = history.Keep(Small(), null);
        history.Wait();
        Assert.Equal([second!, first!], history.Find("invoice").Select(e => e.Id));
    });

    [Fact]
    public void OffKeepsNothingAndMakesNoFolder() => Sta.Run(() =>
    {
        _on = false;
        var history = New();
        Assert.Null(history.Keep(Small(), null));
        history.Wait();
        Assert.False(Directory.Exists(Folder));
        Assert.Empty(history.Find("invoice"));
    });

    [Fact]
    public void ALaterVersionOfACaptureReplacesTheEarlierOne() => Sta.Run(() =>
    {
        var history = New();
        var first = history.Keep(Small(), null);
        history.Wait();
        var second = history.Keep(Small(), first);
        Assert.False(File.Exists(history.PathOf(first!))); // at once: it may show what a blur now hides
        history.Wait();
        Assert.Equal(second, Assert.Single(history.Find("invoice")).Id);
        Assert.Single(Pictures());

        _on = false; // switched off between two copies: the earlier version still goes
        Assert.Null(history.Keep(Small(), second));
        Assert.Empty(Pictures());
    });

    [Fact]
    public void TheOldestGoesPastTheNumberCap() => Sta.Run(() =>
    {
        var history = New(maxCount: 2);
        var ids = Enumerable.Range(0, 3).Select(_ => history.Keep(Small(), null)!).ToList();
        history.Wait();
        Assert.Equal([ids[2], ids[1]], history.Find("invoice").Select(e => e.Id));
        Assert.Equal(2, Pictures().Length);
    });

    [Fact]
    public void TheOldestGoesPastTheSizeCapAndAPictureLargerThanItIsNotKept() => Sta.Run(() =>
    {
        var history = New();
        history.Keep(Small(), null);
        history.Wait();
        var one = new FileInfo(Assert.Single(Pictures())).Length;

        var two = New(maxBytes: one * 2 + one / 2);
        two.Keep(Small(), null);
        var last = two.Keep(Small(), null);
        two.Wait();
        Assert.Equal(2, Pictures().Length);
        Assert.Equal(last, two.Find("invoice")[0].Id);

        var none = New(maxBytes: one - 1);
        none.Keep(Small(), null);
        none.Wait();
        Assert.Empty(Pictures());
        Assert.Empty(none.Find("invoice"));
    });

    [Fact]
    public void ClearDeletesPicturesAndTextAndNothingElse() => Sta.Run(() =>
    {
        var history = New();
        history.Keep(Small(), null);
        history.Wait();
        File.WriteAllText(Path.Combine(Folder, "mine.txt"), "not ours");
        File.WriteAllText(Path.Combine(Folder, "index.json.damaged"), "old words");

        Assert.True(history.Clear());

        Assert.Equal(["mine.txt"], Directory.GetFiles(Folder).Select(Path.GetFileName));
        Assert.Empty(history.Find("invoice"));
        Assert.True(New().Clear()); // nothing there is fine too
    });

    [Fact]
    public void ClearSaysSoWhenAFileCannotGo() => Sta.Run(() =>
    {
        var history = New();
        history.Keep(Small(), null);
        history.Wait();
        using (new FileStream(Pictures()[0], FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(history.Clear());
        Assert.True(history.Clear());
    });

    [Fact]
    public void NothingComesBackWhenClearedWhileBeingRead() => Sta.Run(() =>
    {
        using var reading = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        var history = New(read: _ => { reading.Set(); go.Wait(5000); return "invoice"; });
        history.Keep(Small(), null);
        Assert.True(reading.Wait(5000));
        Assert.True(history.Clear());
        go.Set();
        history.Wait();
        Assert.Empty(history.Find("invoice"));
        Assert.Empty(New().Find("invoice"));
        Assert.Empty(Pictures());
    });

    [Fact]
    public void TextIsReadAtTheLowestPriorityOffTheCallersThread() => Sta.Run(() =>
    {
        ThreadPriority? priority = null;
        var background = false;
        var history = New(read: _ => { priority = Thread.CurrentThread.Priority; background = Thread.CurrentThread.IsBackground; return "x"; });
        history.Keep(Small(), null);
        history.Wait();
        Assert.Equal(ThreadPriority.Lowest, priority);
        Assert.True(background); // it ends with Dockhaven
    });

    [Fact]
    public void WithoutALanguageThePictureIsKeptWithoutTextAndReadLater() => Sta.Run(() =>
    {
        _text = null;
        var history = New();
        var first = history.Keep(Small(), null);
        history.Wait();
        Assert.Single(Pictures());
        Assert.Empty(history.Find("invoice"));

        _text = "invoice"; // the language is there now: the next capture takes the unread one along
        var later = New();
        var second = later.Keep(Small(), null);
        later.Wait();
        Assert.Equal([second!, first!], later.Find("invoice").Select(e => e.Id));
    });

    [Fact]
    public void AReaderThatFailsKeepsThePictureAndEndsTheWork() => Sta.Run(() =>
    {
        var history = New(read: _ => throw new InvalidOperationException("boom"));
        history.Keep(Small(), null);
        history.Wait();
        Assert.Single(Pictures());
    });

    [Fact]
    public void ADamagedIndexIsKeptAsideAndThePicturesAreStillCleared() => Sta.Run(() =>
    {
        var history = New();
        history.Keep(Small(), null);
        history.Wait();
        File.WriteAllText(Path.Combine(Folder, "index.json"), "{ not json");

        var again = New();
        Assert.Empty(again.Find("invoice"));
        Assert.True(File.Exists(Path.Combine(Folder, "index.json.damaged")));
        Assert.Single(Pictures());
        Assert.True(again.Clear());
        Assert.Empty(Directory.GetFiles(Folder));
    });

    [Fact]
    public void AnIndexCannotPointOutsideTheFolder() => Sta.Run(() =>
    {
        Directory.CreateDirectory(Folder);
        var outside = Path.Combine(_root, "outside.png");
        File.WriteAllText(outside, "x");
        File.WriteAllText(Path.Combine(Folder, "index.json"),
            """[{"Id":"..\\outside.png","Taken":"2026-12-30T10:00:00","Text":"invoice"},null,{"Id":null,"Text":"invoice"}]""");
        var history = New();
        Assert.Empty(history.Find("invoice"));
        history.Remove("..\\outside.png");
        Assert.True(File.Exists(outside));
    });

    private static ScreenCapture.VisibleWindow Window(uint process, int x, int y, int width, int height) =>
        new((nint)process, 1, process, new Int32Rect(x, y, width, height));

    [Fact]
    public void ACaptureShowingAnExcludedAppIsNotKept()
    {
        var names = new Dictionary<uint, string> { [1] = "notepad", [2] = "KeePass" };
        string? Name(uint id) => names.GetValueOrDefault(id);
        var area = new Int32Rect(0, 0, 500, 500);
        var seen = new[] { Window(1, 0, 0, 500, 500), Window(2, 499, 499, 100, 100) };

        Assert.True(CaptureHistory.Shows(area, seen, "keepass.exe", Name));
        Assert.True(CaptureHistory.Shows(area, seen, "chrome، KEEPASS", Name));
        Assert.False(CaptureHistory.Shows(area, seen, "chrome", Name));
        Assert.False(CaptureHistory.Shows(new Int32Rect(0, 0, 499, 499), seen, "keepass", Name)); // only beside it
        Assert.False(CaptureHistory.Shows(area, seen, "  , ", Name));
        Assert.True(CaptureHistory.Shows(area, [Window(9, 10, 10, 5, 5)], "keepass", Name)); // a program that cannot be named
        Assert.False(CaptureHistory.Shows(area, [Window(9, 10, 10, 5, 5)], "", Name));
    }

    [Theory]
    [InlineData(800, 600, 2600, 1)]
    [InlineData(1200, 16000, 2600, 7)]
    [InlineData(7680, 2160, 2600, 4)]
    public void ALargePictureIsReadInOverlappingPieces(int width, int height, int most, int count)
    {
        var pieces = CaptureHistory.Pieces(width, height, most).ToList();
        Assert.Equal(count, pieces.Count);
        Assert.All(pieces, p => Assert.True(p.Width <= most && p.Height <= most && p.X >= 0 && p.Y >= 0 && p.X + p.Width <= width && p.Y + p.Height <= height));
        foreach (var at in pieces.Select(p => p.Y).Distinct().Where(y => y > 0))
            Assert.Contains(pieces, p => p.Y < at && p.Y + p.Height - at >= 200); // a line on the seam is whole in one of them
        Assert.Equal(width, pieces.Max(p => p.X + p.Width));
        Assert.Equal(height, pieces.Max(p => p.Y + p.Height));
    }

    [Fact]
    public void ItReadsWithTheLanguagesThePersonUsesAndEnglish()
    {
        string[] available = ["de-DE", "en-US", "ar-SA", "tr-TR", "fr-FR"];
        Assert.Equal(["ar-SA", "tr-TR", "en-US"], CaptureHistory.Languages(available, "ar", ["tr-TR", "ar-IQ"]));
        Assert.Equal(["de-DE", "en-US"], CaptureHistory.Languages(available, "de", []));
        Assert.Equal(["de-DE"], CaptureHistory.Languages(["de-DE"], "tr", []));
        Assert.Empty(CaptureHistory.Languages([], "en", ["en-US"]));
    }

    /// <summary>One kept picture, held open so that Windows will not delete it, then removed.</summary>
    private string HeldWhileRemoved(CaptureHistory history)
    {
        var id = history.Keep(Small(), null)!;
        history.Wait();
        using (new FileStream(history.PathOf(id), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            history.Remove(id);
            Assert.True(File.Exists(history.PathOf(id)));
            Assert.Empty(history.Find("invoice"));
        }
        return id;
    }

    [Fact]
    public void APictureThatCouldNotBeDeletedGoesWithTheNextCapture() => Sta.Run(() =>
    {
        var history = New();
        var held = HeldWhileRemoved(history);
        history.Keep(Small(), null);
        history.Wait();
        Assert.False(File.Exists(history.PathOf(held)));
        Assert.Single(history.Find("invoice"));
    });

    [Fact]
    public void APictureThatCouldNotBeDeletedGoesAtTheNextStart() => Sta.Run(() =>
    {
        var held = HeldWhileRemoved(New());
        var later = New();
        Assert.Empty(later.Find("invoice"));
        later.Retry();
        Assert.Empty(Pictures());
        Assert.False(File.Exists(Path.Combine(Folder, "delete.txt")));
    });

    [Fact]
    public void WhatClearCouldNotDeleteIsTriedAgain() => Sta.Run(() =>
    {
        var history = New();
        history.Keep(Small(), null);
        history.Wait();
        using (new FileStream(Pictures()[0], FileMode.Open, FileAccess.Read, FileShare.Read)) Assert.False(history.Clear());
        New().Retry();
        Assert.Empty(Pictures());
    });

    [Fact]
    public void AnUnreadPictureIsReadWhileAnotherHandleMayDeleteIt() => Sta.Run(() =>
    {
        _text = null;
        var history = New();
        var first = history.Keep(Small(), null)!;
        history.Wait();
        _text = "invoice";
        var later = New();
        using (new FileStream(later.PathOf(first), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 4096, FileOptions.DeleteOnClose))
        {
            later.Keep(Small(), null);
            later.Wait();
            Assert.Contains(first, later.Find("invoice").Select(e => e.Id));
        }
    });

    [Fact]
    public void SwitchingOffStopsWhatIsStillWaiting() => Sta.Run(() =>
    {
        var caller = Environment.CurrentManagedThreadId;
        // On when the capture leaves the editor, off by the time the history's own thread gets to it.
        var history = new CaptureHistory(() => Folder, () => Environment.CurrentManagedThreadId == caller, _ => _text, () => _now);
        Assert.NotNull(history.Keep(Small(), null));
        history.Wait();
        Assert.Empty(Pictures());
    });

    [Fact]
    public void ACaptureShowingAnUnkeptCaptureIsNotKept()
    {
        var area = new Int32Rect(0, 0, 500, 500);
        static string? Name(uint id) => "Dockhaven";
        var pin = new[] { Window(7, 100, 100, 50, 50) };
        Assert.True(CaptureHistory.Shows(area, pin, "keepass", Name, handle => handle == 7));
        Assert.False(CaptureHistory.Shows(area, pin, "keepass", Name, _ => false));
        Assert.False(CaptureHistory.Shows(new Int32Rect(200, 200, 50, 50), pin, "keepass", Name, _ => true));
        Assert.False(CaptureHistory.Shows(area, pin, "", Name, _ => true)); // nothing is excluded any more
    }

    [Fact]
    public void UninstallDeletesTheHistoryAndOneFailureSkipsNothing() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var history = New();
        history.Keep(Small(), null);
        history.Wait();
        var startup = false;
        AppInstallation.RemoveWhatStays(() => throw new IOException("held"), history, () => startup = true);
        Assert.Empty(Pictures());
        Assert.True(startup);
    });

    [Fact]
    public void AResetRemovesTheHistory() => Sta.Run(() =>
    {
        var history = New();
        history.Keep(Small(), null);
        history.Wait();
        var data = Path.Combine(_root, "data");
        Directory.CreateDirectory(data);
        var searches = new QuickSearchHistory(() => Path.Combine(data, "s.json"), () => true);
        var names = new FileNameIndex(Path.Combine(data, "n.bin"));
        Assert.NotNull(App.MoveSettingsAside(data, ".aside", searches, names, history));
        Assert.Empty(Pictures());
    });

    [Fact]
    public void ARestoredBackupNeverSwitchesItOn()
    {
        var method = typeof(SettingsBackup).GetMethod("WithoutOutsideAccess", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var cleaned = (byte[])method.Invoke(null, ["""{"CaptureHistory":{"Enabled":true}}"""u8.ToArray()])!;
        Assert.Contains("\"CaptureHistory\": null", System.Text.Encoding.UTF8.GetString(cleaned));
        Assert.DoesNotContain(SettingsBackup.Files, file => file.Contains("capture", StringComparison.OrdinalIgnoreCase));
    }
}
