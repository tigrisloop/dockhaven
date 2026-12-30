using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace Dockhaven.Services;

internal sealed class VerifiedGitHubUpdates(string repository, VerifiedGitHubDownloads downloads)
    : GithubSource($"https://github.com/{repository}", null, false, downloads)
{
    public override async Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger, string? appId, string channel,
        Guid? stagingId = null, VelopackAsset? latestLocalRelease = null)
    {
        var feed = await base.GetReleaseFeed(logger, appId, channel, stagingId, latestLocalRelease).ConfigureAwait(false);
        feed.Assets = feed.Assets.Cast<GitBaseAsset>().Where(MatchesGitHubAsset).Cast<VelopackAsset>().ToArray();
        return feed;
    }

    private bool MatchesGitHubAsset(GitBaseAsset asset)
    {
        if (asset.PackageId != AppInstallation.PackId || asset.Version is null || asset.FileName is not { } fileName ||
            asset.Type is not (VelopackAssetType.Full or VelopackAssetType.Delta) ||
            !ValidPackageName(fileName))
            return false;
        if (!asset.Release.Assets.Any(item => item.Name == fileName)) return false;
        var url = GetAssetUrlFromName(asset.Release, fileName);
        if (downloads.Find(url) is not { } verified || asset.Version.ToString() != verified.Version.ToString() || asset.Size != verified.Size)
            return false;
        var digest = Convert.ToHexString(verified.Digest);
        if (!string.Equals(asset.SHA256, digest, StringComparison.OrdinalIgnoreCase)) return false;
        asset.SHA256 = digest;
        return true;
    }

    private static bool ValidPackageName(string name) => Regex.IsMatch(name, @"\A[A-Za-z0-9][A-Za-z0-9._-]{1,150}\.nupkg\z");

    internal static async Task CheckCachedPackageAsync(string packages, VelopackAsset asset)
    {
        if (!ValidPackageName(asset.FileName)) throw new InvalidDataException("Invalid update package filename.");
        var path = Path.Combine(packages, asset.FileName);
        if (!AppInstallation.HasNoRedirects(path)) throw new InvalidDataException("Redirected update package path.");
        if (!File.Exists(path)) return;
        bool verified;
        using (var file = File.OpenRead(path))
            verified = file.Length == asset.Size && string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(file).ConfigureAwait(false)),
                asset.SHA256, StringComparison.Ordinal);
        // The SDK skips existing target files. Discard anything that cannot be verified against the published archive.
        if (!verified) File.Delete(path);
    }
}

internal sealed class VerifiedGitHubDownloads(string repository, HttpClient client) : IFileDownloader
{
    private const int FeedLimit = 4 * 1024 * 1024;
    private readonly Dictionary<string, ReleaseUpdate> _assets = new(StringComparer.OrdinalIgnoreCase);

    internal ReleaseUpdate? Find(string url) => _assets.GetValueOrDefault(url);

    internal static ReleaseUpdate? ParseAsset(string repository, Version version, JsonElement asset)
    {
        if (!asset.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String ||
            !Regex.IsMatch(name.GetString()!, @"\A[A-Za-z0-9][A-Za-z0-9._-]{1,180}\z") ||
            !asset.TryGetProperty("state", out var state) || !state.ValueEquals("uploaded") ||
            !asset.TryGetProperty("browser_download_url", out var rawUrl) ||
            !asset.TryGetProperty("size", out var rawSize) || rawSize.ValueKind != JsonValueKind.Number ||
            !rawSize.TryGetInt64(out var size) || size is <= 0 or > ReleaseUpdate.MaximumInstallerSize ||
            !asset.TryGetProperty("digest", out var digest) || digest.ValueKind != JsonValueKind.String ||
            !Regex.IsMatch(digest.GetString()!, @"\Asha256:[0-9a-fA-F]{64}\z")) return null;

        var url = new Uri($"https://github.com/{repository}/releases/download/v{version}/{name.GetString()}");
        if (rawUrl.ValueKind != JsonValueKind.String ||
            !string.Equals(rawUrl.GetString(), url.AbsoluteUri, StringComparison.OrdinalIgnoreCase)) return null;
        return new ReleaseUpdate(version, url, size, Convert.FromHexString(digest.GetString()![7..]));
    }

    public async Task<string> DownloadString(string url, IDictionary<string, string>? headers = null, double timeout = 30)
    {
        var uri = new Uri(url);
        if (uri.Scheme != Uri.UriSchemeHttps || uri.Host != "api.github.com" || !uri.IsDefaultPort ||
            uri.AbsolutePath != $"/repos/{repository}/releases") throw new InvalidDataException("Unexpected GitHub API URL.");
        var bytes = await ReadBounded(uri, FeedLimit).ConfigureAwait(false);
        using var metadata = JsonDocument.Parse(bytes);
        _assets.Clear();
        foreach (var release in metadata.RootElement.EnumerateArray())
        {
            if (!release.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
                !release.TryGetProperty("prerelease", out var prerelease) || prerelease.ValueKind != JsonValueKind.False ||
                !release.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String ||
                tag.GetString() is not { Length: > 1 } text || !Version.TryParse(text[1..], out var version) ||
                version.Build < 0 || version.Revision >= 0 || text != $"v{version}") continue;
            foreach (var item in release.GetProperty("assets").EnumerateArray())
                if (ParseAsset(repository, version, item) is { } asset) _assets.TryAdd(asset.Download.AbsoluteUri, asset);
        }
        return Encoding.UTF8.GetString(bytes);
    }

    public async Task<byte[]> DownloadBytes(string url, IDictionary<string, string>? headers = null, double timeout = 30)
    {
        var asset = Find(url) ?? throw new InvalidDataException("Missing GitHub download digest.");
        if (asset.Size > FeedLimit) throw new InvalidDataException("Update feed is too large.");
        var bytes = await ReadBounded(asset.Download, (int)asset.Size).ConfigureAwait(false);
        if (bytes.Length != asset.Size || !SHA256.HashData(bytes).AsSpan().SequenceEqual(asset.Digest))
            throw new InvalidDataException("GitHub update feed failed verification.");
        return bytes;
    }

    public Task DownloadFile(string url, string targetFile, Action<int> progress, IDictionary<string, string>? headers = null,
        double timeout = 30, CancellationToken cancelToken = default) =>
        (Find(url) ?? throw new InvalidDataException("Missing GitHub download digest."))
            .DownloadAsync(client, targetFile, progress, cancelToken, overwrite: true);

    private async Task<byte[]> ReadBounded(Uri url, int limit)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var bytes = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(bytes, deadline.Token).ConfigureAwait(false)) != 0)
        {
            if (buffer.Length + count > limit) throw new InvalidDataException("GitHub response exceeded its size limit.");
            buffer.Write(bytes, 0, count);
        }
        return buffer.ToArray();
    }
}
