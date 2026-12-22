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

    [Theory]
    [InlineData(true, true, (int)InstallScope.CurrentUser, false, (int)MigrationAction.None)]
    [InlineData(false, false, null, false, (int)MigrationAction.None)]
    [InlineData(false, true, (int)InstallScope.CurrentUser, false, (int)MigrationAction.Move)]
    [InlineData(false, true, (int)InstallScope.AllUsers, false, (int)MigrationAction.AllUsersNotice)]
    [InlineData(false, true, null, false, (int)MigrationAction.PortableNotice)]
    [InlineData(false, true, null, true, (int)MigrationAction.Unsafe)]
    [InlineData(false, true, (int)InstallScope.CurrentUser, true, (int)MigrationAction.Unsafe)]
    public void OnlyAHealthyCurrentUserRegistrationAllowsAutomaticMigration(bool installed, bool release,
        int? scope, bool uncertain, int expected) => Assert.Equal((MigrationAction)expected, InnoMigration.Decide(installed, release, (InstallScope?)scope, uncertain));

    [Theory]
    [InlineData(null, 0, false)]
    [InlineData("\"C:\\Legacy\\Dockhaven.exe\"", 0, true)]
    [InlineData("\"C:\\Legacy\\Dockhaven.exe\" --startup", 0, true)]
    [InlineData("\"C:\\Legacy\\Dockhaven.exe\"", 3, false)]
    [InlineData("\"C:\\Other\\Dockhaven.exe\"", 0, false)]
    public void StartupIsMovedOnlyWhenEnabledForOldCopy(string? command, byte approval, bool moved) =>
        Assert.Equal(moved ? "\"C:\\New\\Dockhaven.exe\"" : null,
            Preferences.MigratedStartupCommand(command, [approval], @"C:\Legacy\Dockhaven.exe", @"C:\New\Dockhaven.exe"));

    [Theory]
    [InlineData("\"C:\\Legacy Dockhaven\\unins000.exe\"", true)]
    [InlineData(@"C:\Legacy Dockhaven\unins001.exe", true)]
    [InlineData("\"C:\\Legacy Dockhaven\\unins000.exe\" /SILENT", false)]
    [InlineData(@"C:\Legacy Dockhaven\..\Elsewhere\unins000.exe", false)]
    [InlineData(@"\\server\Legacy Dockhaven\unins000.exe", false)]
    [InlineData(@"C:\Legacy Dockhaven\unins000.exe:stream", false)]
    [InlineData(@"C:\Legacy Dockhaven\Dockhaven.exe", false)]
    public void OnlyDirectLocalInnoUninstallerIsAccepted(string command, bool valid) =>
        Assert.Equal(valid, InnoMigration.ValidateUninstallCommand(@"C:\Legacy Dockhaven", command) is not null);

    [Theory]
    [InlineData(@"C:\Local", false)]
    [InlineData(@"C:\Local\Dockhaven", false)]
    [InlineData(@"C:\Local\Dockhaven\custom", false)]
    [InlineData(@"C:\Local\tigrisloop.Dockhaven", false)]
    [InlineData(@"C:\Local\Dockhaven-old", true)]
    public void MigrationMayNeverUninstallInsideOrAroundSettings(string folder, bool safe) =>
        Assert.Equal(safe, InnoMigration.SafeOldLocation(Path.Combine(folder, "Dockhaven.exe"),
            @"C:\Local\Dockhaven", @"C:\TestProfile", @"C:\Local\tigrisloop.Dockhaven"));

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
