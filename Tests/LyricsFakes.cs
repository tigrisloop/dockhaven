using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>A pretend LRCLIB: records every request and answers from a function. No test touches the real network.</summary>
internal sealed class FakeHandler : HttpMessageHandler
{
    internal sealed record Seen(Uri Uri, Dictionary<string, string> Headers);

    private readonly Func<Seen, CancellationToken, Task<HttpResponseMessage>> _respond;
    private int _active;
    public List<Seen> Requests { get; } = [];
    public int MostAtOnce { get; private set; }

    public FakeHandler(Func<Seen, HttpResponseMessage> respond) => _respond = (seen, _) => Task.FromResult(respond(seen));
    public FakeHandler(Func<Seen, CancellationToken, Task<HttpResponseMessage>> respond) => _respond = respond;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        headers["User-Agent"] = request.Headers.UserAgent.ToString();
        var seen = new Seen(request.RequestUri!, headers);
        lock (Requests) { Requests.Add(seen); MostAtOnce = Math.Max(MostAtOnce, ++_active); }
        try { return await _respond(seen, token); }
        finally { lock (Requests) _active--; }
    }

    internal static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    internal static HttpResponseMessage NotFound() => Json("""{"statusCode":404,"name":"TrackNotFound"}""", HttpStatusCode.NotFound);

    internal static HttpResponseMessage Busy(HttpStatusCode status, int retryAfterSeconds)
    {
        var response = new HttpResponseMessage(status) { Content = new ThrowingContent() };
        response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(retryAfterSeconds));
        return response;
    }

    /// <summary>A body that fails the test when somebody reads it (an error page must never be parsed).</summary>
    private sealed class ThrowingContent : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => throw new InvalidOperationException("The body was read.");
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override Task<Stream> CreateContentReadStreamAsync() => throw new InvalidOperationException("The body was read.");
    }
}

/// <summary>An engine wired to a fake handler, a fake clock, a throw-away cache folder and a recording "wait".</summary>
internal sealed class LyricsRig : IDisposable
{
    public DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
    public readonly List<TimeSpan> Waits = [];
    public readonly string Folder = Path.Combine(Path.GetTempPath(), "lyrics-test-" + Guid.NewGuid().ToString("N"));
    public readonly FakeHandler Handler;
    public string? AppId;
    public Lyrics.Line[] Local = [];
    public LyricsEngine Engine { get; private set; }

    public LyricsRig(Func<FakeHandler.Seen, HttpResponseMessage> respond) : this(new FakeHandler(respond)) { }

    public LyricsRig(FakeHandler handler)
    {
        Handler = handler;
        Engine = Build();
    }

    private LyricsEngine Build()
    {
        var client = new LrclibClient(Handler, LrclibClient.UserAgentFor("1.2.0"), () => Now, () => AppId,
            (span, _) => { Waits.Add(span); return Task.CompletedTask; }, () => 0.5);
        var engine = new LyricsEngine(client, new LyricsCache(Folder, () => Now), (_, _) => Local) { Enabled = true };
        return engine;
    }

    /// <summary>A new engine on the same cache folder (the dock was restarted).</summary>
    public void Restart() => Engine = Build();

    public Task<Lyrics.Result> Find(string title = "Halo", string artist = "Beyonce", string album = "I Am", double seconds = 261, string? player = null) =>
        Engine.LookupAsync(title, artist, album, seconds, player);

    public int Count => Handler.Requests.Count;

    public void Dispose() { try { Directory.Delete(Folder, true); } catch (IOException) { } }

    internal const string Synced = """{"trackName":"Halo","artistName":"Beyonce","albumName":"I Am","duration":261,"instrumental":false,"hasWordSync":false,"plainLyrics":"Remember","syncedLyrics":"[00:01.00] Remember those walls"}""";
}
