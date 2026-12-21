using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Dockhaven.Services;

/// <summary>
/// A polite client for LRCLIB (https://lrclib.net/docs): it names itself in the User-Agent, sends one request at a time with a short
/// gap, obeys Retry-After (plus up to 30 % jitter) for every later request too, treats 404 as "no lyrics", and never reads the body
/// of an error or of anything that is not JSON. The HTTP handler, the clock, the waiting and the jitter are parameters (tests).
/// </summary>
internal sealed partial class LrclibClient : IDisposable
{
    internal const string Host = "https://lrclib.net";
    internal static readonly TimeSpan MinimumGap = TimeSpan.FromMilliseconds(250), LongestWait = TimeSpan.FromSeconds(10), DefaultRetry = TimeSpan.FromSeconds(2);
    private const long MaximumBodyBytes = 2 * 1024 * 1024;

    /// <summary>One record of the library (a lyrics entry).</summary>
    internal sealed record Record(string Track, string Artist, string Album, double Duration, bool Instrumental, bool HasWordSync, string? Synced, string? Plain, string? LyricsFile);

    internal enum Outcome { Found, NotFound, Failed }

    internal sealed record Reply(Outcome Outcome, IReadOnlyList<Record> Records)
    {
        internal static Reply Failed { get; } = new(Outcome.Failed, []);
        internal static Reply None { get; } = new(Outcome.NotFound, []);
    }

    private readonly HttpClient _http;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<string?> _appId;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<double> _jitter;
    private readonly string _userAgent;
    private readonly SemaphoreSlim _one = new(1, 1);
    private DateTimeOffset _notBefore = DateTimeOffset.MinValue, _lastSent = DateTimeOffset.MinValue;

    public LrclibClient(HttpMessageHandler handler, string userAgent, Func<DateTimeOffset>? clock = null, Func<string?>? appId = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null, Func<double>? jitter = null)
    {
        _http = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(8), };
        _userAgent = userAgent;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _appId = appId ?? (() => null);
        _delay = delay ?? ((span, token) => Task.Delay(span, token));
        _jitter = jitter ?? (() => Random.Shared.NextDouble());
    }

    /// <summary>"Dockhaven v1.2.0 (https://github.com/tigrisloop/dockhaven)"</summary>
    internal static string UserAgentFor(string version) => $"Dockhaven v{version.TrimStart('v', 'V')} (https://github.com/tigrisloop/dockhaven)";

    [GeneratedRegex("^[A-Za-z0-9._-]{1,100}$")]
    private static partial Regex SafeAppId();

    /// <summary>GET /api/get: the best match for the exact track. The length is sent only when it is within LRCLIB's 1 to 3600 s.</summary>
    internal Task<Reply> GetAsync(string track, string artist, string album, double seconds, CancellationToken token)
    {
        var query = $"track_name={Uri.EscapeDataString(track)}&artist_name={Uri.EscapeDataString(artist)}";
        if (album.Length > 0) query += "&album_name=" + Uri.EscapeDataString(album);
        if (seconds is >= 1 and <= 3600) query += "&duration=" + (int)Math.Round(seconds);
        return SendAsync($"{Host}/api/get?{query}", single: true, token);
    }

    /// <summary>GET /api/search by track (and artist), or by one free text.</summary>
    internal Task<Reply> SearchAsync(string? track, string? artist, string? text, CancellationToken token)
    {
        var query = text is { Length: > 0 }
            ? "q=" + Uri.EscapeDataString(text)
            : "track_name=" + Uri.EscapeDataString(track ?? "") + (artist is { Length: > 0 } ? "&artist_name=" + Uri.EscapeDataString(artist) : "");
        return SendAsync($"{Host}/api/search?{query}", single: false, token);
    }

    private async Task<Reply> SendAsync(string url, bool single, CancellationToken token)
    {
        await _one.WaitAsync(token).ConfigureAwait(false);
        try
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                // A Retry-After from an earlier request (maybe for another song) still holds.
                var wait = _notBefore - _clock();
                if (wait > LongestWait) return Reply.Failed;
                var gap = _lastSent + MinimumGap - _clock();
                if (gap > wait) wait = gap;
                if (wait > TimeSpan.Zero) await _delay(wait, token).ConfigureAwait(false);

                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
                request.Headers.TryAddWithoutValidation("Accept", "application/json");
                if (_appId() is { } id && SafeAppId().IsMatch(id)) request.Headers.TryAddWithoutValidation("Lrclib-App-Id", id);

                HttpResponseMessage response;
                try
                {
                    _lastSent = _clock();
                    response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                }
                catch (HttpRequestException) { return Reply.Failed; }
                catch (TaskCanceledException) when (!token.IsCancellationRequested) { return Reply.Failed; } // the 8 s timeout
                catch (IOException) { return Reply.Failed; }

                using (response)
                {
                    switch ((int)response.StatusCode)
                    {
                        case 200:
                            return await ReadRecordsAsync(response, single, token).ConfigureAwait(false);
                        case 404:
                            return Reply.None;
                        case 429 or 503:
                            var pause = RetryAfter(response);
                            _notBefore = _clock() + pause;
                            if (attempt == 0 && pause <= LongestWait) continue;
                            return Reply.Failed;
                        default:
                            return Reply.Failed;
                    }
                }
            }
            return Reply.Failed;
        }
        finally { _one.Release(); }
    }

    /// <summary>How long the server asked us to wait (seconds or a date), at least a little, plus up to 30 % jitter.</summary>
    private TimeSpan RetryAfter(HttpResponseMessage response)
    {
        var asked = response.Headers.RetryAfter is { } header
            ? header.Delta ?? (header.Date is { } date ? date - _clock() : DefaultRetry)
            : DefaultRetry;
        if (asked < TimeSpan.Zero) asked = TimeSpan.Zero;
        if (asked > TimeSpan.FromHours(1)) asked = TimeSpan.FromHours(1);
        return asked + TimeSpan.FromTicks((long)(asked.Ticks * 0.3 * Math.Clamp(_jitter(), 0, 1)));
    }

    private static async Task<Reply> ReadRecordsAsync(HttpResponseMessage response, bool single, CancellationToken token)
    {
        // The body is only read when it says it is JSON: an edge or proxy page is never parsed.
        if (response.Content.Headers.ContentType?.MediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) != true) return Reply.Failed;
        try
        {
            if (response.Content.Headers.ContentLength > MaximumBodyBytes) return Reply.Failed;
            string text;
            await using (var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
            {
                using var buffer = new MemoryStream();
                var chunk = new byte[16 * 1024];
                int read;
                while ((read = await stream.ReadAsync(chunk, token).ConfigureAwait(false)) > 0)
                {
                    buffer.Write(chunk, 0, read);
                    if (buffer.Length > MaximumBodyBytes) return Reply.Failed;
                }
                text = System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
            }
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            var records = new List<Record>();
            if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in root.EnumerateArray().Take(50))
                    if (ToRecord(item) is { } record) records.Add(record);
            }
            else if (single && ToRecord(root) is { } one) records.Add(one);
            return records.Count > 0 ? new Reply(Outcome.Found, records) : Reply.None;
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or IOException or InvalidOperationException)
        {
            return Reply.Failed;
        }
    }

    private static Record? ToRecord(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        string? Text(string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        bool Flag(string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
        var duration = item.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number && d.TryGetDouble(out var seconds) && double.IsFinite(seconds) ? seconds : 0;
        return new Record(Text("trackName") ?? Text("name") ?? "", Text("artistName") ?? "", Text("albumName") ?? "", duration,
            Flag("instrumental"), Flag("hasWordSync"), Text("syncedLyrics"), Text("plainLyrics"), Text("lyricsfile"));
    }

    public void Dispose()
    {
        _http.Dispose();
        _one.Dispose();
    }
}
