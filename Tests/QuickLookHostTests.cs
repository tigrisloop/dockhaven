using System.Windows.Input;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>The keys, the selection and the preview window are all made up: nothing real is hooked, read or shown.</summary>
public sealed class QuickLookHostTests : IDisposable
{
    private const uint Space = 0x20, Escape = 0x1B, A = 0x41, Down = 0x28;
    private const nint Explorer = 100, Other = 200;

    private readonly FakeHooks _system = new();
    private readonly QuickLookHost _host;
    private readonly List<string> _log = [];
    private string[]? _selection = [@"C:\a.txt"];
    private nint _front = Explorer;
    private long _now = 10_000;
    private bool _modifier;
    private int _reads;
    private Action? _whileReading;

    public QuickLookHostTests()
    {
        _host = new QuickLookHost(_system.Host, () => _front, () => _modifier, () => _now,
            _ =>
            {
                Interlocked.Increment(ref _reads);
                _whileReading?.Invoke();
                return _selection;
            },
            action => action(),
            (_, files, closed) =>
            {
                _log.Add("open " + string.Join(",", files));
                return () => { _log.Add("close"); closed(); };
            });
        _host.Apply(new QuickLookSettings(true));
    }

    public void Dispose()
    {
        _host.Dispose();
        _system.Dispose();
    }

    /// <summary>A whole key stroke; waits until the reading thread has dealt with it.</summary>
    private void Press(uint key)
    {
        Assert.False(_system.Key(key), "Quick Look never keeps a key from Windows");
        Assert.False(_system.Key(key, up: true));
        Settle();
    }

    private void Settle() => Settle(_host);

    // Behind what is queued: a plain Invoke runs at Send priority and jumps the queue.
    private static void Settle(QuickLookHost host) => host.Reader?.Invoke(static () => { }, DispatcherPriority.ContextIdle);

    [Fact]
    public void WhileOffThereIsNoHookAndNoThread()
    {
        using var system = new FakeHooks();
        using var host = new QuickLookHost(system.Host);
        host.Apply(null);
        host.Apply(new QuickLookSettings());
        Assert.Equal(0, system.Installs);
        Assert.Null(host.Reader);
    }

    [Fact]
    public void SwitchingOffRemovesTheHook_EndsTheThread_AndClosesThePreview()
    {
        Press(Space);
        var thread = _host.Reader!.Thread;
        Assert.Equal(ApartmentState.STA, thread.GetApartmentState());

        _host.Apply(new QuickLookSettings());

        Assert.False(_system.Has(FakeHooks.Keyboard));
        Assert.Null(_host.Reader);
        Assert.True(thread.Join(5000));
        Assert.Equal([@"open C:\a.txt", "close"], _log);
    }

    [Fact]
    public void SpaceOpensTheSelection_AndASecondSpaceOnItClosesIt()
    {
        Press(Space);
        Press(Space);
        Press(Space);
        Assert.Equal([@"open C:\a.txt", "close", @"open C:\a.txt"], _log);
    }

    [Fact]
    public void SpaceOnAnotherFileReplacesThePreview()
    {
        Press(Space);
        _selection = [@"C:\b.txt"];
        Press(Space);
        Assert.Equal([@"open C:\a.txt", "close", @"open C:\b.txt"], _log);
    }

    [Fact]
    public void AClosedWindowIsForgotten()
    {
        Action? closed = null;
        using var system = new FakeHooks();
        var opened = 0;
        using var host = new QuickLookHost(system.Host, () => Explorer, () => false, () => _now, _ => [@"C:\a.txt"], action => action(),
            (_, _, done) => { opened++; closed = done; return () => { }; });
        host.Apply(new QuickLookSettings(true));
        for (var i = 0; i < 2; i++)
        {
            system.Key(Space);
            system.Key(Space, up: true);
            Settle(host);
            closed!();   // the person closed it with its button
        }
        Assert.Equal(2, opened);
    }

    [Fact]
    public void AHeldSpaceCountsOnce()
    {
        _system.Key(Space);
        _system.Key(Space);
        _system.Key(Space);
        Settle();
        Assert.Equal(1, _reads);
    }

    [Fact]
    public void SpaceWithShiftCtrlAltOrWinIsLeftAlone()
    {
        _modifier = true;
        Press(Space);
        Assert.Equal(0, _reads);
    }

    [Theory]
    [InlineData(0x2Du)] // Insert
    [InlineData(0x14u)] // Caps Lock
    public void SpaceWithTheKeyOfAScreenReaderIsLeftAlone(uint reader)
    {
        _system.Key(reader);
        Press(Space);
        Assert.Equal(0, _reads);
        _system.Key(reader, up: true);
        Press(Space);
        Assert.Equal(1, _reads);
        _system.Key(reader); // its release was never seen: the PC was locked meanwhile
        _now += 6_000;
        Press(Space);
        Assert.Equal(2, _reads);
    }

    [Fact]
    public void RightAfterALetterSpaceIsPartOfTheTypedName()
    {
        Press(A);
        _now += 500;
        Press(Space);
        Assert.Equal(0, _reads);
        _now += 600;
        Press(Space);
        Assert.Equal(1, _reads);
        Press(Down); // moving through the files is not typing
        Press(Space);
        Assert.Equal(2, _reads);
    }

    [Fact]
    public void NothingSelectedOrUnsure_NothingOpens()
    {
        _selection = null;
        Press(Space);
        _selection = [];
        Press(Space);
        Assert.Empty(_log);
    }

    [Fact]
    public void AFailedReadingOpensNothing_AndTheNextOneStillWorks()
    {
        _whileReading = () => throw new System.Runtime.InteropServices.COMException();
        Press(Space);
        _whileReading = null;
        Press(Space);
        Assert.Equal([@"open C:\a.txt"], _log);
    }

    [Fact]
    public void WhenThePersonMovedOnMeanwhileNothingOpens()
    {
        _whileReading = () => _front = Other;
        Press(Space);
        Assert.Empty(_log);
    }

    [Fact]
    public void ALateAnswerOpensNothing()
    {
        _whileReading = () => _now += 2_500;
        Press(Space);
        Assert.Empty(_log);
    }

    [Fact]
    public void AHungExplorerIsNotAskedAgain_UntilItsTimeIsUp()
    {
        using var stuck = new ManualResetEventSlim();
        using var entered = new ManualResetEventSlim();
        var hang = true;
        _whileReading = () =>
        {
            if (!hang) return;
            hang = false;
            entered.Set();
            stuck.Wait(TimeSpan.FromSeconds(30));
        };
        _system.Key(Space);
        _system.Key(Space, up: true);
        Assert.True(entered.Wait(5000));
        var first = _host.Reader!.Thread;

        _system.Key(Space); // still waiting for Explorer: dropped, not queued
        _system.Key(Space, up: true);
        Assert.Equal(1, _reads);

        _now += 11_000;
        Press(Space); // given up on: a new thread reads
        Assert.Equal(2, _reads);
        Assert.NotSame(first, _host.Reader!.Thread);
        Assert.Equal([@"open C:\a.txt"], _log);

        stuck.Set(); // the old answer arrives at last and changes nothing
        Assert.True(first.Join(5000));
        Assert.Equal([@"open C:\a.txt"], _log);
    }


    /// <summary>The key is handled inside the hook, which Windows drops when it is slow: the new thread is not started there.</summary>
    [Fact]
    public void AfterAHungReadingTheHookStartsNoThreadItself()
    {
        using var stuck = new ManualResetEventSlim();
        using var entered = new ManualResetEventSlim();
        using var system = new FakeHooks();
        var queued = new List<Action>();
        var reads = 0;
        using var host = new QuickLookHost(system.Host, () => Explorer, () => false, () => _now,
            _ =>
            {
                if (Interlocked.Increment(ref reads) > 1) return null;
                entered.Set();
                stuck.Wait(TimeSpan.FromSeconds(30));
                return null;
            }, queued.Add, (_, _, _) => () => { });
        host.Apply(new QuickLookSettings(true));
        system.Key(Space);
        system.Key(Space, up: true);
        Assert.True(entered.Wait(5000));
        var first = host.Reader!;

        _now += 11_000;
        system.Key(Space);
        system.Key(Space, up: true);

        Assert.Same(first, host.Reader);
        foreach (var action in queued.ToArray()) action(); // the window thread gets to it
        Assert.NotSame(first, host.Reader);
        Settle(host);
        Assert.Equal(2, reads);
        stuck.Set();
    }
    [Fact]
    public void EscInTheWindowItWasOpenedFromClosesThePreview()
    {
        Press(Escape); // nothing open
        Press(Space);
        _front = Other;
        Press(Escape);
        Assert.Equal([@"open C:\a.txt"], _log);
        _front = Explorer;
        Press(Escape);
        Press(Escape);
        Assert.Equal([@"open C:\a.txt", "close"], _log);
    }

    [Theory]
    [InlineData(Key.Space, ModifierKeys.None, false, false, true)]
    [InlineData(Key.Space, ModifierKeys.None, true, false, false)] // the key that opened it is still held
    [InlineData(Key.Space, ModifierKeys.None, false, true, false)] // on a button Space presses the button, as everywhere
    [InlineData(Key.Space, ModifierKeys.Control, false, false, false)]
    [InlineData(Key.Enter, ModifierKeys.None, false, false, false)]
    public void ASecondSpaceInThePreviewClosesIt(Key key, ModifierKeys modifiers, bool repeat, bool onButton, bool closes) =>
        Assert.Equal(closes, QuickLookHost.ClosesPreview(key, modifiers, repeat, onButton));
}
