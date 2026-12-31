using System.Security.Cryptography;
using System.Text.Json;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>A release file is used only with its own repository's address and a SHA-256 from GitHub.</summary>
public sealed class ReleaseAssetTests
{
    private const string Repo = "example/dockhaven";
    private const string Name = "releases.win.json";
    private const string Url = $"https://github.com/{Repo}/releases/download/v9.0.1/{Name}";
    private static readonly string Digest = "sha256:" + Convert.ToHexString(SHA256.HashData([1, 2, 3]));

    private static ReleaseUpdate? Parse(string url, string digest, string state = "uploaded", long size = 3)
    {
        using var asset = JsonDocument.Parse(JsonSerializer.Serialize(new { name = Name, state, size, digest, browser_download_url = url }));
        return VerifiedGitHubDownloads.ParseAsset(Repo, new Version(9, 0, 1), asset.RootElement);
    }

    [Fact]
    public void AFileOfTheReleaseIsTaken() => Assert.Equal(Url, Parse(Url, Digest)?.Download.AbsoluteUri);

    [Fact]
    public void AForeignAddressAMissingDigestOrAnUnfinishedUploadIsRefused()
    {
        Assert.Null(Parse("https://example.org/" + Name, Digest));
        Assert.Null(Parse(Url.Replace("v9.0.1", "v9.0.2"), Digest));
        Assert.Null(Parse(Url, "sha256:missing"));
        Assert.Null(Parse(Url, Digest, state: "new"));
        Assert.Null(Parse(Url, Digest, size: ReleaseUpdate.MaximumInstallerSize + 1));
    }
}
