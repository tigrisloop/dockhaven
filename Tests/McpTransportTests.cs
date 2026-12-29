using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using Dockhaven.Services.Mcp;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The test client: stdin lines go through the bridge and the pipe to a real McpServer and back.</summary>
public class McpTransportTests
{
    private sealed class Backend : IMcpBackend
    {
        public Task<string> RunAsync(string tool, JsonObject arguments, bool approved, CancellationToken token) => Task.FromResult("ran " + tool);
        public Task<bool> ConfirmAsync(string tool, string description, CancellationToken token) => Task.FromResult(true);
    }

    [Fact]
    public async Task ARequestTravelsThroughTheBridgeAndThePipe()
    {
        var name = "Dockhaven-mcp-test-" + Guid.NewGuid().ToString("N");
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var server = new McpServer(new Backend(), () => new McpSettings(true, new Dictionary<string, string> { ["list_workspaces"] = "allow" }));
        // The pipe is there before the bridge looks for it: the bridge waits only two seconds, and a busy PC may start the task later.
        using var pipe = McpTransport.CreateServer(name);
        var serving = Task.Run(async () =>
        {
            await pipe.WaitForConnectionAsync(cancel.Token);
            var reader = new StreamReader(pipe, new UTF8Encoding(false));
            var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            while (await McpTransport.ReadLineAsync(reader, 40000, cancel.Token) is { } line)
                if (await server.HandleAsync(line, cancel.Token) is { } reply) await writer.WriteLineAsync(reply);
        });
        var input = new MemoryStream(Encoding.UTF8.GetBytes(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}\n{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"list_workspaces\",\"arguments\":{}}}\n"));
        var output = new MemoryStream();
        var bridge = McpTransport.RunBridgeAsync(input, output, cancel.Token, name);
        // The bridge ends when stdin ends; give the replies a moment to come back first.
        await Task.WhenAny(bridge, Task.Delay(3000));
        await bridge;
        var lines = Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal("list_workspaces", JsonNode.Parse(lines[0])!["result"]!["tools"]![0]!["name"]!.GetValue<string>());
        Assert.Equal("ran list_workspaces", JsonNode.Parse(lines[1])!["result"]!["content"]![0]!["text"]!.GetValue<string>());
        cancel.Cancel();
        try { await serving; } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task WithoutDockhavenEveryRequestGetsAClearError()
    {
        var input = new MemoryStream(Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"ping\"}\nnot json\n"));
        var output = new MemoryStream();
        var code = await McpTransport.RunBridgeAsync(input, output, default, "Dockhaven-mcp-nobody-" + Guid.NewGuid().ToString("N"));
        Assert.Equal(1, code);
        var lines = Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Single(lines);
        Assert.Contains("not running", JsonNode.Parse(lines[0])!["error"]!["message"]!.GetValue<string>());
        Assert.Equal(5, JsonNode.Parse(lines[0])!["id"]!.GetValue<int>());
    }

    [Fact]
    public async Task ALineThatIsTooLongIsRefused() =>
        await Assert.ThrowsAsync<InvalidDataException>(() => McpTransport.ReadLineAsync(new StringReader(new string('a', 500)), 100, default));

    [Fact]
    public void ThePipeIsNamedForTheUser() => Assert.StartsWith("Dockhaven-mcp-S-1-", McpTransport.PipeName);

    [Fact]
    public async Task ALineWithANameGivenTwiceDoesNotEndTheBridge()
    {
        using var input = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("{\"id\":1,\"id\":2}\n"));
        using var output = new MemoryStream();

        Assert.Equal(1, await McpTransport.RunBridgeAsync(input, output, default, "Dockhaven-mcp-nobody-" + Guid.NewGuid().ToString("N")));
    }
}
