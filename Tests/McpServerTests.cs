using System.Text.Json.Nodes;
using Dockhaven.Services.Mcp;
using Xunit;

namespace Dockhaven.Tests;

public class McpServerTests
{
    private sealed class FakeBackend(bool answer = true) : IMcpBackend
    {
        public List<string> Ran { get; } = [];
        public List<string> Asked { get; } = [];
        public Action? WhileAsking { get; init; }
        /// <summary>The tool is set to "ask" while the call waits for its turn.</summary>
        public Action? SetToAsk;
        public Task<string> RunAsync(string tool, JsonObject arguments, bool approved, CancellationToken token)
        {
            if (!approved && SetToAsk is { } change) { change(); throw new McpAskFirstException(); }
            Ran.Add(tool + ":" + arguments.ToJsonString());
            if (tool == "open_workspace" && arguments["id"]?.GetValue<string>() == "missing") throw new McpToolException("No such workspace");
            return Task.FromResult(tool == "read_notifications" ? new string('x', 100_000) : "ok " + tool);
        }
        public Task<bool> ConfirmAsync(string tool, string description, CancellationToken token) { Asked.Add(tool); WhileAsking?.Invoke(); return Task.FromResult(answer); }
    }

    private static McpSettings On(params (string Tool, string State)[] tools) => new(true, tools.ToDictionary(t => t.Tool, t => t.State));
    private static async Task<JsonObject> Call(McpServer server, string json) => JsonNode.Parse((await server.HandleAsync(json, default))!)!.AsObject();
    private static string ToolCall(string name, string args = "{}") => $"{{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{{\"name\":\"{name}\",\"arguments\":{args}}}}}";

    [Theory]
    [InlineData("{\"jsonrpc\":2,\"id\":1,\"method\":\"ping\"}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":5}}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":7}}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":{\"a\":1}}}")]
    public async Task WrongTypesGetAnErrorReplyNotAnException(string json)
    {
        var reply = await new McpServer(new FakeBackend(), () => On(("list_pinned_apps", "allow"))).HandleAsync(json, default);
        Assert.NotNull(reply);
        Assert.NotNull(JsonNode.Parse(reply!)!["error"] ?? JsonNode.Parse(reply!)!["result"]);
    }

    [Fact]
    public async Task InitializeNegotiatesTheVersion()
    {
        var server = new McpServer(new FakeBackend(), () => new());
        Assert.Equal("2024-11-05", (await Call(server, "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\"}}"))["result"]!["protocolVersion"]!.GetValue<string>());
        Assert.Equal("2025-06-18", (await Call(server, "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"1999-01-01\"}}"))["result"]!["protocolVersion"]!.GetValue<string>());
    }

    [Fact]
    public async Task NothingIsListedWhileOffAndOnlyEnabledToolsAfter()
    {
        var off = await Call(new McpServer(new FakeBackend(), () => new()), "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}");
        Assert.Empty(off["result"]!["tools"]!.AsArray());
        var some = await Call(new McpServer(new FakeBackend(), () => On(("list_pinned_apps", "allow"), ("pin_app", "ask"), ("nonsense", "allow"))), "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}");
        Assert.Equal(["list_pinned_apps", "pin_app"], some["result"]!["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()));
    }

    [Fact]
    public async Task ASwitchedOffToolCannotBeCalled()
    {
        var backend = new FakeBackend();
        var reply = await Call(new McpServer(backend, () => On(("list_pinned_apps", "allow"))), ToolCall("open_quick_search"));
        Assert.True(reply["result"]!["isError"]!.GetValue<bool>());
        Assert.Empty(backend.Ran);
    }

    [Fact]
    public async Task EverythingOffWhenTheMasterSwitchIsOff()
    {
        var backend = new FakeBackend();
        var reply = await Call(new McpServer(backend, () => new McpSettings(false, new Dictionary<string, string> { ["list_pinned_apps"] = "allow" })), ToolCall("list_pinned_apps"));
        Assert.True(reply["result"]!["isError"]!.GetValue<bool>());
        Assert.Empty(backend.Ran);
    }

    [Fact]
    public async Task AskToolsNeedAYesAndNoMeansNo()
    {
        var no = new FakeBackend(false);
        var denied = await Call(new McpServer(no, () => On(("open_quick_search", "ask"))), ToolCall("open_quick_search"));
        Assert.True(denied["result"]!["isError"]!.GetValue<bool>());
        Assert.Equal(["open_quick_search"], no.Asked);
        Assert.Empty(no.Ran);
        var yes = new FakeBackend(true);
        var allowed = await Call(new McpServer(yes, () => On(("open_quick_search", "ask"))), ToolCall("open_quick_search"));
        Assert.False(allowed["result"]!["isError"]!.GetValue<bool>());
        Assert.Single(yes.Ran);
    }

    [Fact]
    public async Task AllowRunsWithoutAskingButNotificationsAlwaysAsk()
    {
        var backend = new FakeBackend();
        var server = new McpServer(backend, () => On(("list_workspaces", "allow"), ("read_notifications", "allow")));
        await Call(server, ToolCall("list_workspaces"));
        Assert.Empty(backend.Asked);
        await Call(server, ToolCall("read_notifications"));
        Assert.Equal(["read_notifications"], backend.Asked);
    }

    [Fact]
    public async Task ResultsAreCappedAndArgumentsAreFiltered()
    {
        var backend = new FakeBackend();
        var server = new McpServer(backend, () => On(("read_notifications", "ask"), ("open_workspace", "allow")));
        var big = await Call(server, ToolCall("read_notifications"));
        Assert.True(big["result"]!["content"]![0]!["text"]!.GetValue<string>().Length < McpServer.MaxResultChars + 20);
        await Call(server, ToolCall("open_workspace", "{\"id\":\"w1\",\"command\":\"calc.exe\"}"));
        Assert.Equal("open_workspace:{\"id\":\"w1\"}", backend.Ran.Last());
    }

    [Fact]
    public async Task BadArgumentsAndToolErrorsComeBackAsToolErrors()
    {
        var server = new McpServer(new FakeBackend(), () => On(("open_workspace", "allow")));
        Assert.True((await Call(server, ToolCall("open_workspace")))["result"]!["isError"]!.GetValue<bool>());
        Assert.True((await Call(server, ToolCall("open_workspace", "{\"id\":\"a\\nb\"}")))["result"]!["isError"]!.GetValue<bool>());
        var missing = await Call(server, ToolCall("open_workspace", "{\"id\":\"missing\"}"));
        Assert.Equal("No such workspace", missing["result"]!["content"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task ProtocolErrors()
    {
        var server = new McpServer(new FakeBackend(), () => new());
        Assert.Equal(-32700, (await Call(server, "{not json"))["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32600, (await Call(server, "[1,2]"))["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32601, (await Call(server, "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"resources/list\"}"))["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32602, (await Call(server, ToolCall("format_disk")))["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32600, (await Call(server, new string('a', 20000)))["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task NotificationsGetNoReplyAndPingWorks()
    {
        var server = new McpServer(new FakeBackend(), () => new());
        Assert.Null(await server.HandleAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}", default));
        Assert.NotNull((await Call(server, "{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"ping\"}"))["result"]);
    }

    [Fact]
    public void CleanDropsUnknownToolsAndStatesAndForcesNotificationsToAsk()
    {
        var clean = McpPermissions.Clean(new McpSettings(true, new Dictionary<string, string> { ["nope"] = "allow", ["pin_app"] = "maybe", ["read_notifications"] = "allow", ["list_workspaces"] = "ask" }));
        Assert.Equal(["list_workspaces", "read_notifications"], clean.Tools!.Keys.OrderBy(k => k));
        Assert.Equal("ask", clean.Tools["read_notifications"]);
    }

    [Theory]
    [InlineData("{\"jsonrpc\":\"2.0\",\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"list_pinned_apps\",\"name\":\"list_pinned_apps\"}}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"search_apps\",\"arguments\":{\"query\":\"a\",\"query\":\"b\"}}}")]
    public async Task ANameGivenTwiceGetsAnErrorReplyNotAnException(string json)
    {
        var backend = new FakeBackend();
        var reply = await Call(new McpServer(backend, () => On(("list_pinned_apps", "allow"), ("search_apps", "allow"))), json);

        Assert.NotNull(reply["error"]);
        Assert.Empty(backend.Ran);
    }

    /// <summary>Switched off while the question was on the screen: a "yes" no longer runs anything.</summary>
    [Fact]
    public async Task AYesAfterTheToolWasSwitchedOffRunsNothing()
    {
        var settings = On(("open_quick_search", "ask"), ("list_pinned_apps", "allow"));
        var backend = new FakeBackend { WhileAsking = () => settings = On(("list_pinned_apps", "allow")) };

        var reply = await Call(new McpServer(backend, () => settings), ToolCall("open_quick_search"));

        Assert.True(reply["result"]!["isError"]!.GetValue<bool>());
        Assert.Empty(backend.Ran);
    }

    /// <summary>Second check: a call that was allowed when it came is asked about when the rule says "ask" at its turn.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACallSetToAskWhileItWaitedIsAskedAndThenRunsOrNot(bool yes)
    {
        var settings = On(("open_quick_search", "allow"));
        var backend = new FakeBackend(yes) { SetToAsk = () => settings = On(("open_quick_search", "ask")) };

        var reply = await Call(new McpServer(backend, () => settings), ToolCall("open_quick_search"));

        Assert.Equal(["open_quick_search"], backend.Asked);
        Assert.Equal(yes ? 1 : 0, backend.Ran.Count);
        Assert.Equal(!yes, reply["result"]!["isError"]!.GetValue<bool>());
    }
}
