using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dockhaven.Models;

namespace Dockhaven.Services.Ai;

/// <summary>The settings of Ask AI, which Mars replaces. Kept so that settings files of 1.1.9 and 1.2.0 still load; nothing reads them.</summary>
public sealed record AskAiSettings(bool Enabled = false, string Provider = "key", string Endpoint = "https://api.openai.com/v1", string Model = "gpt-4o-mini");

/// <summary>Pure rules of the AI client: where a request may go, how long things may be, what an error means. Everything from outside (settings, the answer) is untrusted.</summary>
public static class AskAi
{
    public const int MaxContextChars = 12000, MaxQuestionChars = 1000, MaxAnswerChars = 20000, MaxResponseBytes = 8 * 1024 * 1024; // a stream carries far more than its text
    public const string Key = "key", Local = "local";

    /// <summary>A usable endpoint, or null. Remote services must use https; plain http is allowed only for this PC (localhost, 127.x, ::1) with the local provider. No user name or password in the address.</summary>
    public static Uri? ValidateEndpoint(string? endpoint, string? provider)
    {
        if (string.IsNullOrWhiteSpace(endpoint) || endpoint.Length > 300) return null;
        if (!Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri) || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment) || !string.IsNullOrEmpty(uri.Query)) return null;
        if (uri.Scheme == Uri.UriSchemeHttps) return uri;
        return uri.Scheme == Uri.UriSchemeHttp && provider == Local && IsThisPc(uri) ? uri : null;
    }

    private static bool IsThisPc(Uri uri) => uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);

    /// <summary>Every kind of line break as "\n": Word and Notepad give a bare CR between paragraphs, Word a VT for a manual break.</summary>
    internal static string Lines(string text) => text.Replace('\v', '\n').ReplaceLineEndings("\n");

    public static string Clip(string? text, int max)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var clean = new string(Lines(text).Where(c => !char.IsControl(c) || c is '\n' or '\t').ToArray());
        return clean.Length <= max ? clean : clean[..max];
    }

    /// <summary>The UiText key that tells the user what went wrong.</summary>
    public static string ErrorKey(HttpStatusCode? status, Exception? error)
    {
        if (error is TaskCanceledException or TimeoutException) return "AiTimeout";
        if (error is not null) return "AiNoConnection";
        return status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "AiWrongKey",
            HttpStatusCode.NotFound => "AiWrongModel",
            HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or (HttpStatusCode)529 => "AiBusy", // 529: Anthropic is overloaded
            _ => "AiFailed",
        };
    }

    /// <summary>Right-to-left when the answer starts with Arabic letters.</summary>
    public static bool IsRightToLeft(string? text) => text is not null && text.FirstOrDefault(c => char.IsLetter(c)) is var first && first is >= '֐' and <= 'ࣿ';

    public static bool LooksPrivate(string? windowTitle) =>
        windowTitle is not null && new[] { "InPrivate", "Incognito", "Private Browsing", "Private window" }.Any(m => windowTitle.Contains(m, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// The API keys, one for each host, encrypted for this Windows user with DPAPI in their own file. A key is only ever given out
/// for the host it was saved for: if the address later changes (for example through an edited settings file) it is not sent there.
/// Never logged, never in a backup or an export. The file holds pairs of lines (host, key), so the one key of earlier versions is read too.
/// </summary>
public static class AiKeyStore
{
    private static string PathFor(string? directory) => Path.Combine(directory ?? App.DataDirectory, "ai-key.bin");
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Dockhaven.AskAi.v2");

    /// <summary>Saves the key of one host; an empty key removes it. False when the key holds a line break or another control character.</summary>
    public static bool Save(string? key, string host, string? directory = null)
    {
        key = key?.Trim() ?? "";
        host = host.Trim();
        if (host.Length == 0 || key.Any(char.IsControl) || host.Any(char.IsControl)) return false;
        var keys = Read(directory);
        if (key.Length > 0) keys[host] = key;
        else keys.Remove(host);
        var path = PathFor(directory);
        if (keys.Count == 0) { File.Delete(path); return true; }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var text = string.Join('\n', keys.Select(pair => pair.Key.ToLowerInvariant() + "\n" + pair.Value));
        File.WriteAllBytes(path, ProtectedData.Protect(Encoding.UTF8.GetBytes(text), Entropy, DataProtectionScope.CurrentUser));
        return true;
    }

    /// <summary>The key saved for this host, or null.</summary>
    public static string? Load(string host, string? directory = null) => Read(directory).GetValueOrDefault(host.Trim());

    public static void Clear(string host, string? directory = null) => Save("", host, directory);

    /// <summary>The hosts a key is saved for, so that each one can be removed.</summary>
    public static IReadOnlyList<string> Hosts(string? directory = null) => Read(directory).Keys.Order().ToList();

    private static Dictionary<string, string> Read(string? directory)
    {
        var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(PathFor(directory))) return keys;
            var lines = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(PathFor(directory)), Entropy, DataProtectionScope.CurrentUser)).Split('\n');
            for (var i = 0; i + 1 < lines.Length; i += 2) keys[lines[i]] = lines[i + 1];
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException) { }
        return keys;
    }
}

/// <summary>
/// The one AI client. It sends a request to the provider the person chose and reads the answer as it arrives. No redirects
/// (a redirect could carry the key to another host), and the key is looked up by the host the request goes to.
/// Nothing is logged: not the text, not the answer.
/// </summary>
internal static class AskAiClient
{
    private const int MaxOutputTokens = 16000;
    private const string AnthropicVersion = "2026-10-21";

    /// <summary>
    /// Sends the prompt and calls <paramref name="onText"/> (on the caller's context) with each piece of the answer.
    /// The error is a UiText key, or null when the answer is complete. Text is what arrived; it is empty for a refusal,
    /// and then the pieces already shown have to go. It does not throw for a failed or a cancelled request.
    /// </summary>
    internal static async Task<(string Text, string? ErrorKey)> StreamAsync(MarsSettings settings, MarsPrompt prompt, Action<string> onText,
        CancellationToken token, HttpMessageHandler? handler = null, Func<string, string?>? keyFor = null, TimeSpan? idle = null)
    {
        if (Mars.Address(settings) is not { } address) return ("", "AiBadAddress");
        if (settings.Model.Length == 0) return ("", "AiWrongModel");
        var key = (keyFor ?? (host => AiKeyStore.Load(host)))(address.Host)?.Trim();
        if (string.IsNullOrEmpty(key) && !Mars.RunsHere(settings.Provider)) return ("", "AiNoKey");

        var answer = new StringBuilder();
        // The longest silence that is waited out. A model on this PC is loaded on the first request, which takes a while.
        var wait = idle ?? TimeSpan.FromSeconds(Mars.RunsHere(settings.Provider) ? 180 : 60);
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(token);
        quiet.CancelAfter(wait);
        try
        {
            var path = settings.Provider switch
            {
                Mars.Anthropic => "/messages",
                Mars.Gemini => "/models/" + Uri.EscapeDataString(settings.Model) + ":streamGenerateContent?alt=sse",
                _ => "/chat/completions"
            };
            using var http = Http(settings.Provider, handler);
            using var request = Request(HttpMethod.Post, settings.Provider, address, path, key);
            request.Content = new StringContent(Body(settings, prompt), Encoding.UTF8, "application/json");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, quiet.Token);
            if (!response.IsSuccessStatusCode) return ("", await FailureAsync(response, quiet.Token));
            await using var stream = await response.Content.ReadAsStreamAsync(quiet.Token);

            // Server-sent events, line by line. Only the "data:" lines count: each provider names the kind of event inside.
            using var line = new MemoryStream();
            var chunk = new byte[8192];
            var total = 0;
            int read;
            while ((read = await stream.ReadAsync(chunk, quiet.Token)) > 0)
            {
                if ((total += read) > AskAi.MaxResponseBytes) return (answer.ToString(), "AiFailed");
                quiet.CancelAfter(wait);
                for (var i = 0; i < read; i++)
                {
                    if (chunk[i] != '\n') { line.WriteByte(chunk[i]); continue; }
                    var end = Take(settings.Provider, Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length), answer, onText);
                    line.SetLength(0);
                    if (end is null) continue;
                    if (end == "MarsRefused") return ("", end);
                    var text = answer.ToString();
                    return (text, end.Length > 0 ? end : string.IsNullOrWhiteSpace(text) ? "AiEmpty" : null);
                }
            }
            return (answer.ToString(), "AiFailed"); // the stream stopped before the provider said it was done
        }
        catch (OperationCanceledException) { return (answer.ToString(), token.IsCancellationRequested ? "MarsStopped" : "AiTimeout"); }
        catch (FormatException) { return ("", "AiWrongKey"); } // a key with characters no header can carry
        catch (Exception ex) when (ex is HttpRequestException or IOException) { return (answer.ToString(), "AiNoConnection"); }
    }

    /// <summary>The models the provider offers, read from the provider: none is preset.</summary>
    internal static async Task<(IReadOnlyList<string> Models, string? ErrorKey)> ModelsAsync(MarsSettings settings, CancellationToken token,
        HttpMessageHandler? handler = null, Func<string, string?>? keyFor = null)
    {
        if (Mars.Address(settings) is not { } address) return ([], "AiBadAddress");
        var key = (keyFor ?? (host => AiKeyStore.Load(host)))(address.Host)?.Trim();
        if (string.IsNullOrEmpty(key) && !Mars.RunsHere(settings.Provider)) return ([], "AiNoKey");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var path = settings.Provider switch { Mars.Anthropic => "/models?limit=1000", Mars.Gemini => "/models?pageSize=1000", _ => "/models" };
            using var http = Http(settings.Provider, handler);
            using var request = Request(HttpMethod.Get, settings.Provider, address, path, key);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (!response.IsSuccessStatusCode) return ([], await FailureAsync(response, limit.Token));
            if (await ReadAsync(response, AskAi.MaxResponseBytes, limit.Token) is not { } body) return ([], "AiFailed");

            var json = Json(body);
            var gemini = settings.Provider == Mars.Gemini;
            var models = (json?[gemini ? "models" : "data"] as JsonArray ?? [])
                .Where(m => !gemini || (m?["supportedGenerationMethods"] as JsonArray ?? []).Any(method => Str(method) == "generateContent"))
                .Select(m => gemini ? Str(m?["name"])?.Replace("models/", "") : Str(m?["id"]))
                .OfType<string>()
                .Where(id => id.Length is > 0 and <= 100 && !id.Any(char.IsControl))
                .Distinct().Order(StringComparer.Ordinal).ToList();
            return (models, models.Count == 0 ? "AiEmpty" : null);
        }
        catch (OperationCanceledException) { return ([], token.IsCancellationRequested ? "MarsStopped" : "AiTimeout"); }
        catch (FormatException) { return ([], "AiWrongKey"); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return ([], "AiFailed"); }
        catch (Exception ex) when (ex is HttpRequestException or IOException) { return ([], "AiNoConnection"); }
    }

    private static HttpClient Http(string provider, HttpMessageHandler? handler)
    {
        // A server on this PC is never reached through a proxy. The time limit is the caller's: an answer may take minutes.
        var client = handler is null
            ? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = !Mars.RunsHere(provider) })
            : new HttpClient(handler, false);
        client.Timeout = Timeout.InfiniteTimeSpan;
        return client;
    }

    private static HttpRequestMessage Request(HttpMethod method, string provider, Uri address, string path, string? key)
    {
        var request = new HttpRequestMessage(method, new Uri(address.ToString().TrimEnd('/') + path));
        if (provider == Mars.Anthropic) request.Headers.Add("anthropic-version", AnthropicVersion);
        if (string.IsNullOrEmpty(key)) return request;
        if (key.Any(c => c is < ' ' or > '~')) { request.Dispose(); throw new FormatException(); }
        if (provider == Mars.Anthropic) request.Headers.Add("x-api-key", key);
        else if (provider == Mars.Gemini) request.Headers.Add("x-goog-api-key", key);
        else request.Headers.Authorization = new("Bearer", key);
        return request;
    }

    /// <summary>Each provider's own request shape.</summary>
    private static string Body(MarsSettings settings, MarsPrompt prompt)
    {
        static JsonObject Message(string role, string text) => new() { ["role"] = role, ["content"] = text };
        static JsonObject Parts(string text) => new() { ["parts"] = new JsonArray(new JsonObject { ["text"] = text }) };
        var turns = prompt.Turns.Select(t => (t.Assistant, t.Text)).ToList();
        JsonObject body;
        switch (settings.Provider)
        {
            case Mars.Gemini:
                body = new()
                {
                    ["systemInstruction"] = Parts(prompt.System),
                    ["contents"] = new JsonArray(turns.Select(t => { var turn = Parts(t.Text); turn["role"] = t.Assistant ? "model" : "user"; return (JsonNode)turn; }).ToArray())
                };
                break;
            case Mars.Anthropic:
                body = new()
                {
                    ["model"] = settings.Model,
                    ["max_tokens"] = MaxOutputTokens,
                    ["system"] = prompt.System,
                    ["messages"] = new JsonArray(turns.Select(t => (JsonNode)Message(t.Assistant ? "assistant" : "user", t.Text)).ToArray()),
                    ["stream"] = true
                };
                break;
            default:
                body = new()
                {
                    ["model"] = settings.Model,
                    ["messages"] = new JsonArray([Message("system", prompt.System), .. turns.Select(t => Message(t.Assistant ? "assistant" : "user", t.Text))]),
                    ["stream"] = true
                };
                break;
        }
        return body.ToJsonString();
    }

    /// <summary>One line of the stream. Null: go on. Empty: the answer is complete. Else the UiText key it ended with.</summary>
    private static string? Take(string provider, string line, StringBuilder answer, Action<string> onText)
    {
        if (!line.StartsWith("data:", StringComparison.Ordinal)) return null;
        var data = line[5..].Trim();
        if (data == "[DONE]") return "";
        string? text, end;
        try { (text, end) = Read(provider, Json(data)); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return "AiFailed"; }

        var piece = AskAi.Clip(text?.Replace("\r", ""), int.MaxValue); // a piece can end between a CR and its LF
        var room = AskAi.MaxAnswerChars - answer.Length;
        if (piece.Length > room) { piece = piece[..room]; end = "MarsCutOff"; }
        if (piece.Length > 0)
        {
            answer.Append(piece);
            onText(piece);
        }
        return end;
    }

    private static (string? Text, string? End) Read(string provider, JsonNode? data)
    {
        if (provider == Mars.Anthropic)
            return Str(data?["type"]) switch
            {
                "content_block_delta" when Str(data!["delta"]?["type"]) == "text_delta" => (Str(data["delta"]!["text"]), null),
                "message_delta" => (null, Str(data!["delta"]?["stop_reason"]) switch
                {
                    null => null,
                    "refusal" => "MarsRefused",
                    "max_tokens" or "model_context_window_exceeded" => "MarsCutOff",
                    _ => ""
                }),
                "message_stop" => (null, ""),
                "error" => (null, Str(data!["error"]?["type"]) is "overloaded_error" or "rate_limit_error" ? "AiBusy" : "AiFailed"),
                _ => (null, null)
            };

        if (data?["error"] is not null) return (null, "AiFailed");
        if (provider == Mars.Gemini)
        {
            if (data?["promptFeedback"]?["blockReason"] is not null) return (null, "MarsRefused");
            var candidate = (data?["candidates"] as JsonArray)?.FirstOrDefault();
            var parts = candidate?["content"]?["parts"] as JsonArray ?? [];
            return (string.Concat(parts.Where(p => p?["thought"] is null).Select(p => Str(p?["text"]))), Str(candidate?["finishReason"]) switch
            {
                null => null,
                "STOP" => "",
                "MAX_TOKENS" => "MarsCutOff",
                "SAFETY" or "RECITATION" or "BLOCKLIST" or "PROHIBITED_CONTENT" or "SPII" or "LANGUAGE" or "IMAGE_SAFETY" => "MarsRefused",
                _ => "AiFailed"
            });
        }

        var choice = (data?["choices"] as JsonArray)?.FirstOrDefault();
        if (!string.IsNullOrEmpty(Str(choice?["delta"]?["refusal"]))) return (null, "MarsRefused");
        return (Str(choice?["delta"]?["content"]), Str(choice?["finish_reason"]) switch
        {
            null => null,
            "length" => "MarsCutOff",
            "content_filter" => "MarsRefused",
            _ => ""
        });
    }

    /// <summary>A name given twice is refused here: it would throw only later, where the object is first read.</summary>
    private static JsonNode? Json(string text) => JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false });

    private static string? Str(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static async Task<string> FailureAsync(HttpResponseMessage response, CancellationToken token)
    {
        // Gemini answers a wrong key with a plain "bad request"; the reason is in the body.
        if (response.StatusCode == HttpStatusCode.BadRequest && (await ReadAsync(response, 16 * 1024, token))?.Contains("API_KEY_INVALID") == true)
            return "AiWrongKey";
        return AskAi.ErrorKey(response.StatusCode, null);
    }

    /// <summary>The whole body, or null when it is larger than <paramref name="most"/>.</summary>
    private static async Task<string?> ReadAsync(HttpResponseMessage response, int most, CancellationToken token)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var body = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk, token)) > 0)
        {
            if (body.Length + read > most) return null;
            body.Write(chunk, 0, read);
        }
        return Encoding.UTF8.GetString(body.ToArray());
    }
}
