using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using Dockhaven.Services;
using Velopack;
using Xunit;

namespace Dockhaven.Tests;

public sealed class VelopackTests
{
    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, true, true)]
    [InlineData(false, false, false, true)]
    public void UpdatesAreOptedInOrManual(bool background, bool notify, bool auto, bool expected) =>
        Assert.Equal(expected, App.ShouldCheckUpdates(new Preferences { UpdateNotify = notify, AutoUpdate = auto }, background));

    [Fact]
    public void StartupCommandRecognizesStubButNotReplaceableExecutable()
    {
        Assert.True(Preferences.IsCurrentStartupCommand($"\"{AppInstallation.Stub}\" --startup", AppInstallation.Stub));
        Assert.False(Preferences.IsCurrentStartupCommand($"\"{AppInstallation.Current}\"", AppInstallation.Stub));
    }

    [Fact]
    public void AnOldCopyThatMovesHereIsToldThatWeArrived()
    {
        var id = Guid.NewGuid();
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, $@"Local\Dockhaven.MigrationReady.{id:N}");
        Assert.False(App.AnswerOldCopy(["--restart"]));
        Assert.False(App.AnswerOldCopy(["--restart", "--migrated-from-inno", "not-an-id"]));
        Assert.False(App.AnswerOldCopy(["--restart", "--migrated-from-inno", Guid.NewGuid().ToString("N")])); // nobody waits for it
        Assert.False(ready.WaitOne(0));
        Assert.True(App.AnswerOldCopy(["--restart", "--migrated-from-inno", id.ToString("N")]));
        Assert.True(ready.WaitOne(0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GithubFeedIsVerifiedBeforeUse(bool tampered)
    {
        const string repo = "test/test";
        const string name = "releases.win.json";
        const string url = "https://github.com/test/test/releases/download/v1.2.0/" + name;
        var bytes = new byte[] { 1, 2, 3 };
        using var client = new HttpClient(new ResponseHandler(uri => uri.Host == "api.github.com"
            ? new StringContent(JsonSerializer.Serialize(new[] { new { tag_name = "v1.2.0", draft = false, prerelease = false,
                assets = new[] { new { name, state = "uploaded", browser_download_url = url, size = bytes.Length,
                    digest = "sha256:" + Convert.ToHexString(SHA256.HashData(bytes)) } } } }))
            : new ByteArrayContent(tampered ? [1, 2, 4] : bytes)));
        var downloader = new VerifiedGitHubDownloads(repo, client);
        await downloader.DownloadString("https://api.github.com/repos/test/test/releases");
        if (tampered) await Assert.ThrowsAsync<InvalidDataException>(() => downloader.DownloadBytes(url));
        else Assert.Equal(bytes, await downloader.DownloadBytes(url));
        await Assert.ThrowsAsync<InvalidDataException>(() => downloader.DownloadBytes("https://example.org/releases.win.json"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CachedPackageMustMatchThePublishedDigestBeforeItCanBeReused(bool tampered)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            const string file = "tigrisloop.Dockhaven-1.2.0-full.nupkg";
            var path = Path.Combine(folder.FullName, file);
            byte[] payload = [1, 2, 3];
            File.WriteAllBytes(path, tampered ? [1, 2, 4] : payload);
            await VerifiedGitHubUpdates.CheckCachedPackageAsync(folder.FullName, new VelopackAsset
            {
                FileName = file, Size = payload.Length, SHA256 = Convert.ToHexString(SHA256.HashData(payload))
            });
            Assert.Equal(!tampered, File.Exists(path));
        }
        finally { folder.Delete(recursive: true); }
    }

    private sealed class ResponseHandler(Func<Uri, HttpContent> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = respond(request.RequestUri!) });
    }
}
