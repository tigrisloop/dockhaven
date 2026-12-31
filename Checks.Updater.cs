using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using Dockhaven.Services;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace Dockhaven;

internal static partial class Checks
{
    internal static async Task CheckReleaseUpdater(TextWriter log)
    {
        const string repo = "dockhaven-test/dockhaven";
        const string name = AppInstallation.PackId + "-1.0.0-full.nupkg";
        const string url = "https://github.com/" + repo + "/releases/download/v9.0.1/" + name;
        byte[] body = [1, 2, 3, 4];
        var digest = "sha256:" + Convert.ToHexString(SHA256.HashData(body));
        var version = new Version(9, 0, 1);
        ReleaseUpdate? Asset(string from, string checksum)
        {
            using var document = JsonDocument.Parse(JsonSerializer.Serialize(new
                { name, state = "uploaded", browser_download_url = from, size = body.Length, digest = checksum }));
            return VerifiedGitHubDownloads.ParseAsset(repo, version, document.RootElement);
        }
        var download = body;
        using var client = new HttpClient(new UpdateFixture(request => request.AbsoluteUri == url
            ? new(HttpStatusCode.OK) { Content = new ByteArrayContent(download) }
            : throw new InvalidOperationException($"Unexpected update URL {request}.")));
        var update = Asset(url, digest) ?? throw new InvalidOperationException("The release package was missed.");
        if (ReleaseUpdate.IsRepository("example/..") || Asset(url, "sha256:missing") is not null || Asset("https://example.org/" + name, digest) is not null)
            throw new InvalidOperationException("The updater accepted invalid release metadata or a repository name.");
        var path = Path.Combine(Path.GetTempPath(), $"Dockhaven-update-check-{Guid.NewGuid():N}.tmp");
        try
        {
            await update.DownloadAsync(client, path);
            if (!(await File.ReadAllBytesAsync(path)).SequenceEqual(body))
                throw new InvalidOperationException("The verified update bytes were not saved.");
            File.Delete(path);
            download = [1, 2, 3, 5];
            try
            {
                await update.DownloadAsync(client, path);
                throw new InvalidOperationException("The updater accepted a tampered installer.");
            }
            catch (InvalidDataException) { }
        }
        finally { File.Delete(path); }
        if (Environment.GetEnvironmentVariable("DOCKHAVEN_VELOPACK_TEST") is { Length: > 0 } folder)
            await CheckLocalVelopackFeed(folder, log);
        log.WriteLine("PASS release updater took the verified Velopack package of this release and rejected invalid metadata and tampered bytes.");
    }

    private static async Task CheckLocalVelopackFeed(string folder, TextWriter log)
    {
        const string testId = "tigrisloop.Dockhaven.UpdaterTest";
        var path = Path.GetFullPath(folder);
        if (!path.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetTempPath()) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(path).StartsWith("Dockhaven-velopack-check-", StringComparison.Ordinal) ||
            !AppInstallation.HasNoRedirects(path)) throw new InvalidDataException("Not a disposable Velopack test directory.");
        var install = Path.Combine(path, "installed");
        var current = Path.Combine(install, "current");
        var packages = Path.Combine(install, "packages");
        var updater = Path.Combine(install, "Update.exe");
        var versionMarker = Path.Combine(current, "fixture-version.txt");
        if (!AppInstallation.HasNoRedirects(updater) || !AppInstallation.HasNoRedirects(packages) ||
            !File.Exists(updater) || !File.ReadAllText(Path.Combine(current, "sq.version")).Contains($"<id>{testId}</id>", StringComparison.Ordinal) ||
            File.ReadAllText(versionMarker).Trim() != "1.0.0") throw new InvalidDataException("Missing Velopack test install.");

        var locator = new TestVelopackLocator(testId, "1.0.0", packages, current, install, updater, "win");
        var manager = new UpdateManager(new SimpleFileSource(new DirectoryInfo(Path.Combine(path, "feed"))), locator: locator);
        var update = await manager.CheckForUpdatesAsync();
        if (update?.TargetFullRelease.Version.ToString() != "1.0.1") throw new InvalidOperationException("Local feed update was missed.");
        var target = update.TargetFullRelease;
        var stale = Path.Combine(packages, target.FileName);
        File.WriteAllText(stale, "incomplete fixture");
        await manager.DownloadUpdatesAsync(update);
        if (File.ReadAllText(stale) != "incomplete fixture")
            throw new InvalidOperationException("The SDK's cached-package behavior changed. Review the extra cache check.");
        await VerifiedGitHubUpdates.CheckCachedPackageAsync(packages, target);
        if (File.Exists(stale)) throw new InvalidOperationException("The cache check accepted an invalid package.");
        int lastProgress = 0;
        await manager.DownloadUpdatesAsync(update, value => lastProgress = value);
        if (lastProgress != 100 || manager.UpdatePendingRestart?.Version.ToString() != "1.0.1")
            throw new InvalidOperationException("Local feed update was not staged.");
        manager.WaitExitThenApplyUpdates(target, silent: true, restart: false);
        for (var attempt = 0; attempt < 100; attempt++)
        {
            try
            {
                if (File.Exists(versionMarker) && File.ReadAllText(versionMarker).Trim() == "1.0.1")
                {
                    log.WriteLine("PASS Velopack local feed selected, downloaded and applied 1.0.1 to a disposable installation.");
                    return;
                }
            }
            catch (IOException) { /* Velopack can be swapping the current folder. */ }
            await Task.Delay(300);
        }
        throw new InvalidOperationException("Native Velopack apply did not swap the fixture version.");
    }

    private sealed class UpdateFixture(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request.RequestUri!));
    }
}
