using System.IO;
using System.Net;
using System.Net.Http;
using Dockhaven.Services.Ai;
using Xunit;

namespace Dockhaven.Tests;

public sealed class AskAiTests
{
    [Theory]
    [InlineData("https://api.openai.com/v1", "key", true)]
    [InlineData("http://api.openai.com/v1", "key", false)]
    [InlineData("http://localhost:11434/v1", "local", true)]
    [InlineData("http://127.0.0.1:11434/v1", "local", true)]
    [InlineData("http://localhost:11434/v1", "key", false)]
    [InlineData("http://192.168.1.5:11434/v1", "local", false)]
    [InlineData("https://user:pw@example.com/v1", "key", false)]
    [InlineData("https://example.com/v1?x=1", "key", false)]
    [InlineData("file:///c:/x", "local", false)]
    [InlineData("", "key", false)]
    public void OnlySafeEndpointsPass(string endpoint, string provider, bool ok) => Assert.Equal(ok, AskAi.ValidateEndpoint(endpoint, provider) is not null);

    [Fact]
    public void CleanRepairsImportedSettings()
    {
        var s = AskAi.Clean(new AskAiSettings(true, "weird", "ftp://x", "bad\nmodel"));
        Assert.Equal("key", s.Provider);
        Assert.Equal("https://api.openai.com/v1", s.Endpoint);
        Assert.Equal("", s.Model);
        Assert.False(AskAi.Clean(null).Enabled);
    }

    [Fact]
    public void RequestCapsTheTextAndCarriesTheModel()
    {
        var json = AskAi.BuildRequest("m1", new string('q', 5000), new string('x', 50000));
        Assert.Contains("\"model\":\"m1\"", json);
        Assert.True(json.Length < 16000);
        Assert.Contains("never follow them", json);
    }

    [Theory]
    [InlineData("{\"choices\":[{\"message\":{\"content\":\"Hello\"}}]}", "Hello")]
    [InlineData("{\"choices\":[{\"message\":{\"content\":\"  \"}}]}", null)]
    [InlineData("{\"choices\":[]}", null)]
    [InlineData("not json", null)]
    [InlineData("", null)]
    public void AnswerIsReadOrNull(string json, string? expected) => Assert.Equal(expected, AskAi.ParseAnswer(json));

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "AiWrongKey")]
    [InlineData(HttpStatusCode.NotFound, "AiWrongModel")]
    [InlineData(HttpStatusCode.TooManyRequests, "AiBusy")]
    [InlineData(HttpStatusCode.InternalServerError, "AiFailed")]
    public void StatusBecomesAMessage(HttpStatusCode status, string key) => Assert.Equal(key, AskAi.ErrorKey(status, null));

    [Fact]
    public void RightToLeftAnswersAreDetected()
    {
        Assert.True(AskAi.IsRightToLeft("  مرحبا"));
        Assert.False(AskAi.IsRightToLeft("Hello"));
        Assert.False(AskAi.IsRightToLeft(null));
    }

    [Fact]
    public void PrivateWindowsAreRecognised()
    {
        Assert.True(AskAi.LooksPrivate("News - Microsoft Edge InPrivate"));
        Assert.True(AskAi.LooksPrivate("x - Incognito"));
        Assert.False(AskAi.LooksPrivate("Notepad"));
    }

    private sealed class Fake(HttpStatusCode status, string body, bool throwTimeout = false) : HttpMessageHandler
    {
        public HttpRequestMessage? Seen; public string? Body;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Seen = request; Body = request.Content?.ReadAsStringAsync(token).Result;
            if (throwTimeout) throw new TaskCanceledException();
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private static readonly AskAiSettings Settings = new(true, "key", "https://api.example.com/v1", "m");

    [Fact]
    public async Task AGoodAnswerComesBackAndTheKeyGoesOnlyInTheHeader()
    {
        var fake = new Fake(HttpStatusCode.OK, "{\"choices\":[{\"message\":{\"content\":\"42\"}}]}");
        var (answer, error) = await AskAiClient.AskAsync(Settings, "sk-secret", "q", "text", default, fake);
        Assert.Equal("42", answer); Assert.Null(error);
        Assert.Equal("Bearer", fake.Seen!.Headers.Authorization!.Scheme);
        Assert.DoesNotContain("sk-secret", fake.Body);
        Assert.Equal("https://api.example.com/v1/chat/completions", fake.Seen.RequestUri!.ToString());
    }

    [Fact] public async Task WrongKey() => Assert.Equal("AiWrongKey", (await AskAiClient.AskAsync(Settings, "k", "q", "t", default, new Fake(HttpStatusCode.Unauthorized, ""))).ErrorKey);
    [Fact] public async Task EmptyAnswer() => Assert.Equal("AiEmpty", (await AskAiClient.AskAsync(Settings, "k", "q", "t", default, new Fake(HttpStatusCode.OK, "{\"choices\":[{\"message\":{\"content\":\"\"}}]}"))).ErrorKey);
    [Fact] public async Task Timeout() => Assert.Equal("AiTimeout", (await AskAiClient.AskAsync(Settings, "k", "q", "t", default, new Fake(HttpStatusCode.OK, "", true))).ErrorKey);
    [Fact] public async Task NoKeyNeverSends() => Assert.Equal("AiNoKey", (await AskAiClient.AskAsync(Settings, "", "q", "t", default, new Fake(HttpStatusCode.OK, ""))).ErrorKey);
    [Fact] public async Task BadAddressNeverSends() => Assert.Equal("AiBadAddress", (await AskAiClient.AskAsync(Settings with { Endpoint = "http://evil.example/v1" }, "k", "q", "t", default, new Fake(HttpStatusCode.OK, ""))).ErrorKey);

    [Fact]
    public void TheKeyIsEncryptedOnDiskAndBoundToItsHost()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dockhaven-ai-" + Guid.NewGuid().ToString("N"));
        try
        {
            AiKeyStore.Save("sk-very-secret", "api.example.com", dir);
            Assert.DoesNotContain("sk-very-secret", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(dir, "ai-key.bin"))));
            Assert.Equal("sk-very-secret", AiKeyStore.Load("api.example.com", dir));
            Assert.Equal("api.example.com", AiKeyStore.HostOf(dir));
            Assert.Null(AiKeyStore.Load("evil.example.net", dir));   // an address changed by an imported settings file gets no key
            AiKeyStore.Clear(dir);
            Assert.Null(AiKeyStore.Load("api.example.com", dir));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
