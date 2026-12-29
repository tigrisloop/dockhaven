using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json.Nodes;

namespace Dockhaven.Services.Mcp;

/// <summary>
/// How an MCP client reaches the running Dockhaven. The client starts <c>Dockhaven.exe --mcp</c> and talks to it on stdin/stdout; that process is only a
/// bridge to a named pipe in the running app, which owns the permissions, the popups and the actions. The pipe belongs to the current user and
/// refuses network clients. There is no TCP port.
/// </summary>
public static class McpTransport
{
    public static string PipeName => "Dockhaven-mcp-" + WindowsIdentity.GetCurrent().User?.Value;

    /// <summary>Reads one line of at most <paramref name="max"/> characters. Null at the end of the stream; throws <see cref="InvalidDataException"/> for a longer line.</summary>
    public static async Task<string?> ReadLineAsync(TextReader reader, int max, CancellationToken token)
    {
        var line = new StringBuilder();
        var one = new char[1];
        while (true)
        {
            var read = await reader.ReadAsync(one.AsMemory(), token);
            if (read == 0) return line.Length == 0 ? null : line.ToString();
            if (one[0] == '\n') return line.ToString().TrimEnd('\r');
            if (line.Length >= max) throw new InvalidDataException("Line too long");
            line.Append(one[0]);
        }
    }

    public static NamedPipeServerStream CreateServer(string? name = null)
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        return NamedPipeServerStreamAcl.Create(name ?? PipeName, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
    }

    /// <summary>The <c>--mcp</c> process: stdin to the pipe and back. When Dockhaven is not running every request gets a clear JSON-RPC error.</summary>
    public static async Task<int> RunBridgeAsync(Stream input, Stream output, CancellationToken token = default, string? pipeName = null)
    {
        var reader = new StreamReader(input, new UTF8Encoding(false));
        var writer = new StreamWriter(output, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        NamedPipeClientStream? pipe = new(".", pipeName ?? PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try { await pipe.ConnectAsync(2000, token); }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException) { pipe.Dispose(); pipe = null; }
        if (pipe is null)
        {
            // Answer every request with the reason; the client shows it to its user.
            while (await ReadLineAsync(reader, McpServer.MaxMessageBytes * 2, token) is { } line)
                if (IdOf(line) is { } id)
                    await writer.WriteLineAsync(McpServer.Error(id, -32000, "Dockhaven is not running, or MCP is switched off in Dockhaven Settings."));
            return 1;
        }
        using (pipe)
        {
            var pipeReader = new StreamReader(pipe, new UTF8Encoding(false));
            var pipeWriter = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            var pending = 0;
            var back = Task.Run(async () =>
            {
                while (await ReadLineAsync(pipeReader, McpServer.MaxResultChars * 4, token) is { } reply)
                {
                    await writer.WriteLineAsync(reply);
                    Interlocked.Decrement(ref pending);
                }
            }, token);
            while (await ReadLineAsync(reader, McpServer.MaxMessageBytes * 2, token) is { } line)
            {
                if (IdOf(line) is not null) Interlocked.Increment(ref pending);
                await pipeWriter.WriteLineAsync(line);
            }
            // Input ended: let the answers still on their way arrive (an "ask" popup can take up to 60 seconds), then close.
            var until = DateTime.UtcNow.AddSeconds(70);
            while (Volatile.Read(ref pending) > 0 && DateTime.UtcNow < until && !back.IsCompleted) await Task.Delay(20, token);
            pipe.Dispose();
            try { await back; } catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidDataException) { }
        }
        return 0;
    }

    private static JsonNode? IdOf(string line)
    {
        try { return JsonNode.Parse(line, documentOptions: new System.Text.Json.JsonDocumentOptions { AllowDuplicateProperties = false }) is JsonObject message && message.ContainsKey("id") ? message["id"]?.DeepClone() ?? JsonValue.Create(0) : null; }
        catch (System.Text.Json.JsonException) { return null; }
    }
}
