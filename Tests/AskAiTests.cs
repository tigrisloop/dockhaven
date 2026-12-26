using System.Net;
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
}
