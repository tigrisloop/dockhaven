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
                Asset("Dockhaven-Setup-9.0.1.exe", releaseUrl + "Dockhaven-Setup-9.0.1.exe", digest),
                Asset(InnoMigration.SetupAsset, setupUrl, setupDigest) }
        });
        var setup = releaseUrl + InnoMigration.SetupAsset;
        var metadata = Metadata(setup, digest);
        var download = body;
        using var client = new HttpClient(new UpdateFixture(request =>
        {
            if (request.AbsoluteUri == "https://api.github.com/repos/" + repo + "/releases/tags/v9.0.1")
                return new(HttpStatusCode.OK) { Content = new StringContent(metadata) };
            if (request.AbsoluteUri == setup)
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(download) };
            throw new InvalidOperationException($"Unexpected update URL {request}.");
        }));
        var version = new Version(9, 0, 1);
        var update = await ReleaseUpdate.CheckAsync(client, repo, version)
            ?? throw new InvalidOperationException("Velopack setup was missed.");
        if (update.Download.AbsoluteUri != setup || ReleaseUpdate.IsRepository("example/.."))
            throw new InvalidOperationException("Setup selection or repository checks failed.");
        metadata = Metadata(setup, digest).Replace("v9.0.1", "v9.0.2");
        if (await ReleaseUpdate.CheckAsync(client, repo, version) is not null)
            throw new InvalidOperationException("Migration accepted a different release.");
        metadata = Metadata(setup, digest, prerelease: true);
        if (await ReleaseUpdate.CheckAsync(client, repo, version) is not null)
            throw new InvalidOperationException("Migration accepted a prerelease.");
        foreach (var invalid in new[] { Metadata(setup, "sha256:missing"), Metadata("https://example.org/setup.exe", digest) })
        {
            metadata = invalid;
            try
            {
                await ReleaseUpdate.CheckAsync(client, repo, version);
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
        log.WriteLine("PASS release updater selected the verified Velopack setup for this release and rejected invalid metadata and tampered bytes.");
    }

    private sealed class UpdateFixture(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request.RequestUri!));
    }
}
