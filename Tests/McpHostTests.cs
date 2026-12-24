using System.Collections.Concurrent;
using System.IO.Pipes;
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
}
