using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public sealed class ReleaseAssetTests
{
    private const string Repo = "example/dockhaven";

    private sealed class Fixture(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
    }

    private static string Release(params string[] names)
    {
        var digest = "sha256:" + Convert.ToHexString(SHA256.HashData([1, 2, 3]));
        return JsonSerializer.Serialize(new
        {
            tag_name = "v9.0.1", draft = false, prerelease = false,
            assets = names.Select(name => new
            {
                name, state = "uploaded", size = 3, digest,
                browser_download_url = $"https://github.com/{Repo}/releases/download/v9.0.1/{name}"
            }).ToArray()
        });
    }

    [Fact]
    public async Task MigrationSelectsOnlyTheVelopackSetup()
    {
        using var client = new HttpClient(new Fixture(Release("Dockhaven.exe", "Dockhaven-Setup-9.0.1.exe", InnoMigration.SetupAsset)));
        var update = await ReleaseUpdate.CheckAsync(client, Repo, new Version(9, 0, 1));
        Assert.Equal($"https://github.com/{Repo}/releases/download/v9.0.1/{InnoMigration.SetupAsset}", update?.Download.AbsoluteUri);
    }

    [Fact]
    public async Task AReleaseWithOnlyTheBareExeOffersNoUpdate()
    {
        using var client = new HttpClient(new Fixture(Release("Dockhaven.exe")));
        await Assert.ThrowsAsync<InvalidDataException>(() => ReleaseUpdate.CheckAsync(client, Repo, new Version(9, 0, 1)));
    }
}
