using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Windows.Threading;
using Dockhaven.Services.Mcp;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The listening loop against a pipe of the test's own name: the real one belongs to the running Dockhaven.</summary>
public class McpHostTests
{
    private static async Task<NamedPipeClientStream> Connect(string name, CancellationToken token)
    {
        var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(5000, token);
        return client;
    }

    /// <summary>Stays with its client until that one leaves, as the real one does.</summary>
    private static async Task Serve(NamedPipeServerStream pipe, CancellationToken token)
    {
        using (pipe)
        {
            var one = new byte[1];
            while (await pipe.ReadAsync(one, token) > 0) { }
        }
    }

    [Fact]
    public async Task FourConnectedClientsAreLoggedOnceNotAtEveryRetry()
    {
        var name = "Dockhaven-mcp-test-" + Guid.NewGuid().ToString("N");
        var lines = new ConcurrentQueue<string>();
        var attempts = 0;
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var listening = McpHost.ListenAsync(() => { Interlocked.Increment(ref attempts); return McpTransport.CreateServer(name); },
            Serve, lines.Enqueue, TimeSpan.FromMilliseconds(10), cancel.Token);

        var clients = new List<NamedPipeClientStream>();
        async Task WaitForRetries()
        {
            var seen = Volatile.Read(ref attempts);
            while (Volatile.Read(ref attempts) < seen + 10) await Task.Delay(10, cancel.Token);
        }

        for (var i = 0; i < 4; i++) clients.Add(await Connect(name, cancel.Token)); // all the pipe allows
        await WaitForRetries();
        Assert.Single(lines);

        // A place comes free and is taken again: that is a new full house, and is said once more.
        clients[0].Dispose();
        clients[0] = await Connect(name, cancel.Token);
        await WaitForRetries();
        Assert.Equal(2, lines.Count);

        foreach (var client in clients) client.Dispose();
        cancel.Cancel();
        await listening;
    }

    /// <summary>A window thread of the test's own that does nothing until it is told to, as a busy one does.</summary>
    private sealed class BusyThread : IDisposable
    {
        private readonly ManualResetEventSlim _free = new();
        internal Dispatcher Dispatcher { get; }

        internal BusyThread()
        {
            var ready = new TaskCompletionSource<Dispatcher>();
            var thread = new Thread(() =>
            {
                ready.SetResult(System.Windows.Threading.Dispatcher.CurrentDispatcher);
                System.Windows.Threading.Dispatcher.Run();
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Dispatcher = ready.Task.GetAwaiter().GetResult();
            Dispatcher.BeginInvoke(DispatcherPriority.Send, () => _free.Wait(TimeSpan.FromSeconds(30)));
        }

        internal void Free() => _free.Set();

        public void Dispose()
        {
            _free.Set();
            Dispatcher.InvokeShutdown();
        }
    }

    private static McpSettings Allowed(bool enabled = true) => new(enabled, new Dictionary<string, string> { ["open_quick_search"] = "allow" });

    [Fact]
    public async Task AQueuedCallDoesNotRunAfterMcpWasSwitchedOff()
    {
        using var window = new BusyThread();
        var settings = Allowed();
        var ran = 0;
        var call = McpHost.OnWindowThread(window.Dispatcher, () => settings, "open_quick_search", () => { ran++; return "ran"; }, default);

        settings = Allowed(enabled: false);
        window.Free();

        await Assert.ThrowsAsync<McpToolException>(() => call);
        Assert.Equal(0, ran);
    }

    /// <summary>Second check: allowed when it was asked for, "ask" when its turn comes: it may not run without the question.</summary>
    [Fact]
    public async Task AQueuedCallDoesNotRunUnaskedAfterItsToolWasSetToAsk()
    {
        using var window = new BusyThread();
        var settings = Allowed();
        var ran = 0;
        var call = McpHost.OnWindowThread(window.Dispatcher, () => settings, "open_quick_search", () => { ran++; return "ran"; }, default);

        settings = new(true, new Dictionary<string, string> { ["open_quick_search"] = "ask" });
        window.Free();

        await Assert.ThrowsAnyAsync<Exception>(() => call);
        Assert.Equal(0, ran);
    }

    [Fact]
    public async Task ACancelledCallIsTakenOutOfTheQueue()
    {
        using var window = new BusyThread();
        using var cancel = new CancellationTokenSource();
        var ran = 0;
        var call = McpHost.OnWindowThread(window.Dispatcher, () => Allowed(), "open_quick_search", () => { ran++; return "ran"; }, cancel.Token);

        cancel.Cancel();
        window.Free();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        Assert.Equal(0, ran);
    }

    [Fact]
    public async Task ACancelledQuestionIsNotPutOnTheScreen()
    {
        using var window = new BusyThread();
        using var cancel = new CancellationTokenSource();
        var shown = 0;
        var asking = McpHost.AskAsync(window.Dispatcher, () => false, _ => { shown++; return true; }, cancel.Token);

        cancel.Cancel();
        window.Free();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking);
        Assert.Equal(0, shown);
    }

    /// <summary>The open question is told to close itself when the call is cancelled, and a "yes" given then does not count.</summary>
    [Fact]
    public async Task AnOpenQuestionIsOverWhenTheCallIsCancelled()
    {
        using var window = new BusyThread();
        using var cancel = new CancellationTokenSource();
        var told = new List<bool>();
        var asking = McpHost.AskAsync(window.Dispatcher, () => false, over =>
        {
            told.Add(over());
            cancel.Cancel();
            told.Add(over());
            return true;
        }, cancel.Token);
        window.Free();

        Assert.False(await asking);
        Assert.Equal([false, true], told);
    }

    /// <summary>The host asks with a dialog that counts for itself; a timer that closes every dialog would close others too.</summary>
    [Fact]
    public void TheHostClosesNoDialogButItsOwn()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "Dockhaven.csproj"))) root = root.Parent;
        var source = File.ReadAllText(Path.Combine(root.FullName, "Services", "Mcp", "McpHost.cs"));

        Assert.DoesNotContain("OfType<GlassDialog>", source);
        Assert.Contains("GlassDialog.ConfirmWithin(", source);
    }
}
