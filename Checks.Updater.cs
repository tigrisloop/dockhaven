using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using Dockhaven.Services;

namespace Dockhaven;

internal static partial class Checks
{
    internal static async Task CheckReleaseUpdater(TextWriter log)
    {
        const string repo = "dockhaven-test/dockhaven";
        const string releaseUrl = "https://github.com/" + repo + "/releases/download/v9.0.1/";
        byte[] body = [1, 2, 3, 4];
        var digest = "sha256:" + Convert.ToHexString(SHA256.HashData(body));
        object Asset(string name, string url, string checksum) => new
        {
            name, state = "uploaded", browser_download_url = url, size = body.Length, digest = checksum
        };
        string Metadata(string setupUrl, string setupDigest, bool prerelease = false) => JsonSerializer.Serialize(new
        {
            tag_name = "v9.0.1", draft = false, prerelease,
            assets = new[] { Asset("Dockhaven.exe", releaseUrl + "Dockhaven.exe", digest),
                Asset("Dockhaven-Setup-9.0.1.exe", setupUrl, setupDigest) }
        });
        var setup = releaseUrl + "Dockhaven-Setup-9.0.1.exe";
        var metadata = Metadata(setup, digest);
        var download = body;
        using var client = new HttpClient(new UpdateFixture(request =>
        {
            if (request.AbsoluteUri == "https://api.github.com/repos/" + repo + "/releases/latest")
                return new(HttpStatusCode.OK) { Content = new StringContent(metadata) };
            if (request.AbsoluteUri == setup)
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(download) };
            throw new InvalidOperationException($"Unexpected update URL {request}.");
        }));
        var current = new Version(9, 0, 0);
        var update = await ReleaseUpdate.CheckAsync(client, repo, current, installed: true)
            ?? throw new InvalidOperationException("Installer update was missed.");
        var portable = await ReleaseUpdate.CheckAsync(client, repo, current, installed: false);
        if (portable?.Download.AbsoluteUri != releaseUrl + "Dockhaven.exe" ||
            await ReleaseUpdate.CheckAsync(client, repo, new Version(9, 0, 1), installed: true) is not null ||
            await ReleaseUpdate.CheckAsync(client, repo, new Version(9, 0, 2), installed: true) is not null ||
            ReleaseUpdate.IsRepository("example/.."))
            throw new InvalidOperationException("Update selection or version checks failed.");
        metadata = Metadata(setup, digest, prerelease: true);
        if (await ReleaseUpdate.CheckAsync(client, repo, current, installed: true) is not null)
            throw new InvalidOperationException("The updater accepted a prerelease.");
        foreach (var invalid in new[] { Metadata(setup, "sha256:missing"), Metadata("https://example.org/setup.exe", digest) })
        {
            metadata = invalid;
            try
            {
                await ReleaseUpdate.CheckAsync(client, repo, current, installed: true);
                throw new InvalidOperationException("The updater accepted invalid release metadata.");
            }
            catch (InvalidDataException) { }
        }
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
        if (DeElevatedLauncher.Decide(false, null, null) != LaunchDecision.UseExistingPath ||
            DeElevatedLauncher.Decide(true, "same", "same") != LaunchDecision.UseShellUser ||
            DeElevatedLauncher.Decide(true, "one", "other") != LaunchDecision.RefuseUserMismatch ||
            DeElevatedLauncher.Decide(true, "one", null) != LaunchDecision.RefuseNoShell ||
            DeElevatedLauncher.IsSameStandardLogon("same", 1, 2, "same", 1, 3, false) ||
            DeElevatedLauncher.IsSameStandardLogon("same", 1, 2, "same", 1, 2, true) ||
            DeElevatedLauncher.CanRunInstaller(null, true, true) ||
            DeElevatedLauncher.CanRunInstaller(DeElevatedLauncher.Commit, false, true) ||
            DeElevatedLauncher.CanRunInstaller(DeElevatedLauncher.Commit, true, false) ||
            !DeElevatedLauncher.CanRunInstaller(DeElevatedLauncher.Commit, true, true))
            throw new InvalidOperationException("Update elevation or shutdown handoff checks failed.");
        var markerDirectory = Path.Combine(Path.GetTempPath(), $"Dockhaven-marker-{Guid.NewGuid():N}");
        var now = DateTimeOffset.UtcNow;
        try
        {
            DeElevatedLauncher.WriteMarker(markerDirectory, update.Version, now);
            if (!DeElevatedLauncher.TakeMarker(markerDirectory, update.Version, now, out bool elevated) || !elevated ||
                DeElevatedLauncher.TakeMarker(markerDirectory, update.Version, now, out _))
                throw new InvalidOperationException("The restart notice was not consumed exactly once.");
        }
        finally { Directory.Delete(markerDirectory, recursive: true); }
        using var local = OpenLocalUpdateFixture();
        if (local is not null)
        {
            var candidate = await ReleaseUpdate.CheckAsync(local, ReleaseUpdate.Repository!, new Version(0, 0, 0), installed: true)
                ?? throw new InvalidOperationException("The local QA fixture has no candidate installer.");
            try { await candidate.DownloadAsync(local, path); }
            finally { File.Delete(path); }
            log.WriteLine($"PASS local update fixture verified {candidate.Version} ({candidate.Size} bytes) without running setup.");
        }
        log.WriteLine("PASS release updater selected installed and portable assets, skipped old and prerelease versions, verified SHA-256 and rejected tampered assets.");
    }

    internal static HttpClient? OpenLocalUpdateFixture(string? installDirectory = null)
    {
#if DOCKHAVEN_UPDATE_TEST
        // Both Windows tokens see the same test-only sidecar next to the installed test build.
        // Its two lines are the target version and the absolute local path of the test installer.
        string fixture = Path.Combine(installDirectory ?? AppContext.BaseDirectory, "Dockhaven.UpdateTest.txt");
        if (!File.Exists(fixture)) return null;
        if (File.ReadAllLines(fixture) is not [var version, var installer] ||
            !Version.TryParse(version, out var target) || target.Build < 0 || target.Revision >= 0 ||
            !Path.IsPathFullyQualified(installer) || !ReleaseUpdate.IsRepository(ReleaseUpdate.Repository))
            throw new InvalidDataException("Invalid test update fixture.");
        string repository = ReleaseUpdate.Repository!;
        string name = $"Dockhaven-Setup-{target}.exe";
        string download = $"https://github.com/{repository}/releases/download/v{target}/{name}";
        using var setup = File.OpenRead(installer);
        long size = setup.Length;
        string digest = "sha256:" + Convert.ToHexString(SHA256.HashData(setup));
        string metadata = JsonSerializer.Serialize(new
        {
            tag_name = $"v{target}", draft = false, prerelease = false,
            assets = new[] { new { name, state = "uploaded", browser_download_url = download, size, digest } }
        });
        return new HttpClient(new UpdateFixture(request =>
        {
            if (request.AbsoluteUri == $"https://api.github.com/repos/{repository}/releases/latest")
                return new(HttpStatusCode.OK) { Content = new StringContent(metadata) };
            if (request.AbsoluteUri == download)
                return new(HttpStatusCode.OK) { Content = new StreamContent(File.OpenRead(installer)) };
            throw new InvalidOperationException($"Unexpected fixture URL {request}.");
        }));
#else
        return null;
#endif
    }

    private sealed class UpdateFixture(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request.RequestUri!));
    }
}
