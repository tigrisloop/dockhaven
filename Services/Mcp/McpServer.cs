using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dockhaven.Services.Mcp;

/// <summary>One tool Dockhaven offers. <see cref="IsAction"/> tools change something; the others only read.</summary>
public sealed record McpTool(string Name, string Description, bool IsAction, JsonObject Schema);

/// <summary>What the running Dockhaven does for a tool call. Every method returns plain text for the client; failures throw <see cref="McpToolException"/>.</summary>
public interface IMcpBackend
{
    /// <summary>Without <paramref name="approved"/>, a tool that is set to "ask" when its turn comes throws <see cref="McpAskFirstException"/>.</summary>
    Task<string> RunAsync(string tool, JsonObject arguments, bool approved, CancellationToken token);
    /// <summary>Asks the user (a popup in Dockhaven) whether this call may go ahead. False on "no" and on no answer after 60 seconds.</summary>
    Task<bool> ConfirmAsync(string tool, string description, CancellationToken token);
}

public sealed class McpToolException(string message) : Exception(message);

/// <summary>The call was not run: its tool wants a question now, and none was answered for it.</summary>
public sealed class McpAskFirstException : Exception;

/// <summary>
/// The Model Context Protocol, spoken by hand over JSON-RPC 2.0 (one JSON message per line): initialize, ping, tools/list, tools/call.
/// No code is loaded and nothing is run from a message: a call can only name one of the fixed tools below, and each tool decides itself what it does.
/// Permissions come first: off tools do not exist for the client, "ask" tools need a click in Dockhaven.
/// </summary>
public sealed class McpServer(IMcpBackend backend, Func<McpSettings> settings)
{
    public const int MaxMessageBytes = 16 * 1024, MaxResultChars = 64 * 1024;
    internal const string SwitchedOff = "This tool is switched off in Dockhaven Settings.";
    /// <summary>Spec versions this server can speak, newest first. A client asking for another one gets the newest.</summary>
    public static readonly string[] ProtocolVersions = ["2025-06-18", "2025-03-26", "2024-11-05"];

    private static JsonObject Obj(params (string Name, string Type, string Description)[] props)
    {
        var properties = new JsonObject();
        foreach (var (name, type, description) in props) properties[name] = new JsonObject { ["type"] = type, ["description"] = description };
        return new JsonObject { ["type"] = "object", ["properties"] = properties, ["required"] = new JsonArray([.. props.Select(p => (JsonNode?)p.Name)]), ["additionalProperties"] = false };
    }

    public static readonly IReadOnlyList<McpTool> Tools =
    [
        new("list_pinned_apps", "List the programs pinned on the Dockhaven dock.", false, Obj()),
        new("list_workspaces", "List the saved workspaces (named sets of programs and window positions).", false, Obj()),
        new("list_installed_apps", "List installed apps by name and id (ids can be pinned with pin_app).", false, Obj()),
        new("search_apps", "Search installed apps by name (like Quick Search, apps only).", false, Obj(("query", "string", "Part of the app name"))),
        new("read_notifications", "Read the latest Windows notifications (sender, title and text). Private: needs its own permission.", false, Obj()),
        new("pin_app", "Pin an installed app to the dock. The id must come from list_installed_apps.", true, Obj(("id", "string", "App id from list_installed_apps"))),
        new("open_workspace", "Open a saved workspace. The id must come from list_workspaces.", true, Obj(("id", "string", "Workspace id from list_workspaces"))),
        new("open_quick_search", "Open the Quick Search window on the user's screen.", true, Obj())
    ];

    /// <summary>One JSON-RPC message in, the reply out (null when the message is a notification and needs none).</summary>
    public async Task<string?> HandleAsync(string line, CancellationToken token)
    {
        // A field with the wrong type (a number where text is expected) must give an error reply, never an exception.
        try { return await HandleCoreAsync(line, token); }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException) { return Error(null, -32600, "Invalid request"); }
    }

    private async Task<string?> HandleCoreAsync(string line, CancellationToken token)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(line) > MaxMessageBytes) return Error(null, -32600, "Message too large");
        JsonNode? root;
        // A name given twice would throw only where the object is first read, so it is refused as it is parsed.
        try { root = JsonNode.Parse(line, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }); }
        catch (JsonException) { return Error(null, -32700, "Parse error"); }
        if (root is not JsonObject message || message["jsonrpc"]?.GetValue<string>() != "2.0" || message["method"] is not JsonValue methodNode || !methodNode.TryGetValue<string>(out var method))
            return Error(null, -32600, "Invalid request");
        var id = message.ContainsKey("id") ? message["id"]?.DeepClone() : null;
        var isNotification = !message.ContainsKey("id");
        try
        {
            JsonNode? result = method switch
            {
                "initialize" => Initialize(message["params"] as JsonObject),
                "ping" => new JsonObject(),
                "tools/list" => ListTools(),
                "tools/call" => await CallAsync(message["params"] as JsonObject, token),
                _ when method.StartsWith("notifications/", StringComparison.Ordinal) => null,
                _ => throw new McpProtocolException(-32601, "Method not found")
            };
            return isNotification ? null : Reply(id, result ?? new JsonObject());
        }
        catch (McpProtocolException ex) { return isNotification ? null : Error(id, ex.Code, ex.Message); }
    }

    private JsonObject Initialize(JsonObject? parameters)
    {
        var asked = parameters?["protocolVersion"]?.GetValue<string>();
        return new JsonObject
        {
            ["protocolVersion"] = ProtocolVersions.Contains(asked) ? asked : ProtocolVersions[0],
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
            ["serverInfo"] = new JsonObject { ["name"] = "dockhaven", ["version"] = "1.1.9" },
            ["instructions"] = "Controls the user's Dockhaven dock. Only tools the user switched on in Dockhaven Settings are listed; actions may ask the user first."
        };
    }

    private JsonObject ListTools()
    {
        var current = McpPermissions.Clean(settings());
        var list = new JsonArray();
        foreach (var tool in Tools.Where(t => McpPermissions.Decide(current, t.Name) != McpDecision.Off))
            list.Add(new JsonObject { ["name"] = tool.Name, ["description"] = tool.Description, ["inputSchema"] = tool.Schema.DeepClone() });
        return new JsonObject { ["tools"] = list };
    }

    private async Task<JsonObject> CallAsync(JsonObject? parameters, CancellationToken token)
    {
        var name = parameters?["name"]?.GetValue<string>();
        var tool = Tools.FirstOrDefault(t => t.Name == name) ?? throw new McpProtocolException(-32602, "Unknown tool");
        var arguments = parameters?["arguments"] as JsonObject ?? [];
        var approved = false;
        while (true)
        {
            switch (McpPermissions.Decide(McpPermissions.Clean(settings()), tool.Name))
            {
                case McpDecision.Off:
                    return Failed(SwitchedOff);
                case McpDecision.Ask when !approved:
                    if (!await backend.ConfirmAsync(tool.Name, Describe(tool, arguments), token)) return Failed("The user did not allow this.");
                    approved = true;
                    continue; // the question can stand for a minute: the tool may have been switched off meanwhile
            }
            // Only the arguments the tool declares are passed on, each as short plain text.
            var clean = new JsonObject();
            foreach (var (key, _) in tool.Schema["properties"]!.AsObject())
            {
                if (arguments[key] is JsonValue value && value.TryGetValue<string>(out var text) && text.Length <= 300 && !text.Any(char.IsControl)) clean[key] = text;
                else if (tool.Schema["required"]!.AsArray().Any(r => r!.GetValue<string>() == key)) return Failed($"Missing or invalid argument: {key}");
            }
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                var text = await backend.RunAsync(tool.Name, clean, approved, timeout.Token);
                if (text.Length > MaxResultChars) text = text[..MaxResultChars] + "\n[cut]";
                return new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }), ["isError"] = false };
            }
            // Set to "ask" while the call waited for its turn: the loop asks, and runs it again.
            catch (McpAskFirstException) when (!approved) { }
            catch (McpToolException ex) { return Failed(ex.Message); }
            catch (OperationCanceledException) { return Failed("Dockhaven did not answer in time."); }
        }
    }

    private static string Describe(McpTool tool, JsonObject arguments) =>
        tool.Description + (arguments.Count > 0 ? "\n" + string.Join(", ", arguments.Select(a => $"{a.Key} = {a.Value?.ToJsonString()?.Trim('"')}")) : "");

    private static JsonObject Failed(string text) => new() { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }), ["isError"] = true };

    private static string Reply(JsonNode? id, JsonNode result) => new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result }.ToJsonString();
    public static string Error(JsonNode? id, int code, string message) =>
        new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } }.ToJsonString();

    private sealed class McpProtocolException(int code, string message) : Exception(message) { public int Code { get; } = code; }
}

public enum McpDecision { Off, Ask, Allow }

/// <summary>
/// Which tools are on. Everything is off until the user turns it on. Stored per tool as "off", "ask" or "allow" ("allow" = without asking);
/// anything else in a file counts as off.
/// </summary>
public sealed record McpSettings(bool Enabled = false, IReadOnlyDictionary<string, string>? Tools = null);

public static class McpPermissions
{
    public static readonly string[] States = ["off", "ask", "allow"];

    public static McpDecision Decide(McpSettings settings, string tool)
    {
        if (!settings.Enabled || settings.Tools is null || !settings.Tools.TryGetValue(tool, out var state)) return McpDecision.Off;
        return state switch { "ask" => McpDecision.Ask, "allow" => McpDecision.Allow, _ => McpDecision.Off };
    }

    /// <summary>Only known tools and known states survive. The private notification reader may never be "allow": it always asks.</summary>
    public static McpSettings Clean(McpSettings? settings)
    {
        if (settings is null) return new();
        var tools = new Dictionary<string, string>();
        foreach (var tool in McpServer.Tools)
        {
            if (settings.Tools is null || !settings.Tools.TryGetValue(tool.Name, out var state) || !States.Contains(state) || state == "off") continue;
            tools[tool.Name] = tool.Name == "read_notifications" && state == "allow" ? "ask" : state;
        }
        return new McpSettings(settings.Enabled, tools);
    }
}
