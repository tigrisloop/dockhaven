using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>One theme of a gallery's index, already checked.</summary>
internal sealed record GalleryEntry(string Id, string Name, string Author, Uri Download, int Size, byte[] Digest)
{
    internal string Sha256 => Convert.ToHexString(Digest).ToLowerInvariant();
}

/// <summary>A gallery's index: its usable themes and how many entries were left out.</summary>
internal sealed record GalleryIndex(IReadOnlyList<GalleryEntry> Themes, int Skipped);

internal enum GalleryState { New, Update, Installed }

/// <summary>
/// A gallery of theme files behind a JSON index at an https address the person typed:
/// {"format": "dockhaven-theme-index", "version": 1, "themes": [{"id", "name", "author", "url", "size", "sha256"}]}.
/// The index and the files are untrusted. Both are size-capped and come over https only, also after a redirect. A theme file is
/// compared with the size and SHA-256 of its entry before it is opened, and then passes <see cref="ThemeFile"/> like an import
/// by hand. Nothing here runs until the page asks for it.
/// </summary>
internal sealed class ThemeGallery
{
    internal const string IndexFormat = "dockhaven-theme-index";
    internal const int MaxIndexBytes = 256 * 1024;
    internal const int MaxEntries = 200;
    private const int MaxAddressLength = 500;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private static readonly Regex EntryId = new(@"\A[a-z0-9][a-z0-9-]{0,63}\z", RegexOptions.CultureInvariant);

    private readonly HttpClient _client;
    private readonly string _folder;

    /// <param name="web">What carries the requests (a stand-in in tests).</param>
    /// <param name="folder">Where a download lies while it is checked.</param>
    internal ThemeGallery(HttpMessageHandler web, string folder)
    {
        _client = new HttpClient(new HttpsOnly(web), disposeHandler: false) { Timeout = Patience };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("Dockhaven-ThemeGallery");
        _folder = folder;
    }

    internal static bool IsEntryId(string? id) => id is not null && EntryId.IsMatch(id);

    /// <summary>The address as a plain https one (no name or password in it), or null.</summary>
    internal static Uri? AddressOf(string? text) =>
        text?.Trim() is { Length: > 0 and <= MaxAddressLength } trimmed && Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && IsPlainHttps(uri)
            ? uri : null;

    private static bool IsPlainHttps(Uri uri) => uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 && uri.Host.Length > 0;

    internal async Task<(GalleryIndex? Index, ThemeFileProblem? Problem)> LoadAsync(Uri address, CancellationToken cancellation = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(Patience);
            using var response = await _client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaxIndexBytes) return (null, new("ThemeGalleryProblemTooBig"));
            using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
            var bytes = new byte[MaxIndexBytes + 1];
            var length = await input.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, timeout.Token);
            return length > MaxIndexBytes ? (null, new("ThemeGalleryProblemTooBig")) : ParseIndex(bytes[..length], address);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            return (null, Failed(address, ex));
        }
    }

    internal async Task<(ThemeFile? Theme, ThemeFileProblem? Problem)> DownloadAsync(GalleryEntry entry, CancellationToken cancellation = default)
    {
        // Our own name: nothing from the index is ever part of a path.
        var path = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ThemeFile.FileExtension);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(Patience);
            // The updater's checked download: the exact size and SHA-256, or it throws.
            await new ReleaseUpdate(new Version(1, 0), entry.Download, entry.Size, entry.Digest)
                .DownloadAsync(_client, path, cancellation: timeout.Token);
            return ThemeFile.Read(path);
        }
        catch (InvalidDataException) { return (null, new("ThemeGalleryProblemCheck")); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return (null, Failed(entry.Download, ex));
        }
        finally
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static ThemeFileProblem Failed(Uri address, Exception ex)
    {
        AppLog.Write($"The theme gallery could not download from {address.IdnHost}: {ex.Message}");
        return new("ThemeGalleryProblemDownload", address.IdnHost);
    }

    internal static (GalleryIndex? Index, ThemeFileProblem? Problem) ParseIndex(byte[] bytes, Uri address)
    {
        var notIndex = ((GalleryIndex?)null, new ThemeFileProblem("ThemeGalleryProblemIndex"));
        JsonDocument document;
        ReadOnlyMemory<byte> json = bytes is [0xEF, 0xBB, 0xBF, ..] ? bytes.AsMemory(3) : bytes;
        try { document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4, AllowDuplicateProperties = false }); }
        catch (JsonException) { return notIndex; }
        using (document)
        try
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Text(root, "format") != IndexFormat || Number(root, "version") is not (>= 1 and var version))
                return notIndex;
            if (version > 1) return (null, new("ThemeGalleryProblemNewer"));
            if (!root.TryGetProperty("themes", out var themes) || themes.ValueKind != JsonValueKind.Array) return notIndex;
            var entries = new List<GalleryEntry>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var skipped = 0;
            foreach (var item in themes.EnumerateArray())
            {
                if (entries.Count < MaxEntries && ReadEntry(item, address) is { } entry && seen.Add(entry.Id)) entries.Add(entry);
                else skipped++;
            }
            return (new GalleryIndex(entries, skipped), null);
        }
        // A broken text (half of a character written as an escape) is only found when it is read.
        catch (InvalidOperationException) { return notIndex; }
    }

    private static GalleryEntry? ReadEntry(JsonElement item, Uri address)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        if (Text(item, "id") is not { } id || !IsEntryId(id)) return null;
        if (ThemeFile.CleanName(Text(item, "name")) is not { } name) return null;
        if (Number(item, "size") is not (> 0 and <= ThemeFile.MaxBytes and var size)) return null;
        if (Text(item, "sha256") is not { Length: 64 } hash || !hash.All(char.IsAsciiHexDigit)) return null;
        if (Text(item, "url") is not { Length: > 0 and <= MaxAddressLength } url || !Uri.TryCreate(address, url, out var download)
            || !IsPlainHttps(download) || !download.AbsolutePath.EndsWith(ThemeFile.FileExtension, StringComparison.OrdinalIgnoreCase))
            return null;
        return new GalleryEntry(id, name, ThemeFile.CleanName(Text(item, "author")) ?? "", download, size, Convert.FromHexString(hash));
    }

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? Number(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

    private static IReadOnlyList<GalleryTheme> Records(DockSettings settings) => settings.ThemeGallery?.Installed ?? [];
    private static IReadOnlyList<ThemeFile> Themes(DockSettings settings) => settings.CustomThemes ?? [];

    /// <summary>The themes the gallery installed that are still there: what it may uninstall.</summary>
    internal static IReadOnlyList<(GalleryTheme Record, ThemeFile Theme)> Installed(DockSettings settings) =>
        (from record in Records(settings)
         where record.Own
         join theme in Themes(settings) on record.ThemeId equals theme.Id
         select (record, theme)).ToList();

    internal static GalleryState StateOf(DockSettings settings, GalleryEntry entry) =>
        Records(settings).FirstOrDefault(record => record.Id == entry.Id) is not { } record || Themes(settings).All(theme => theme.Id != record.ThemeId)
            ? GalleryState.New
            : record.Sha256 == entry.Sha256 ? GalleryState.Installed : GalleryState.Update;

    /// <summary>The settings after the person keeps a theme from the gallery. An update takes the place of the old one.</summary>
    internal static DockSettings Keep(DockSettings settings, GalleryEntry entry, ThemeFile file)
    {
        var records = Records(settings);
        var old = records.FirstOrDefault(record => record.Id == entry.Id);
        var others = records.Where(record => record.Id != entry.Id).ToList();
        // Ours to delete only when it was not there before, or the gallery had put it there.
        var own = Themes(settings).All(theme => theme.Id != file.Id) || records.Any(record => record.ThemeId == file.Id && record.Own);
        var replaced = old is not null && old.ThemeId != file.Id && Removable(old, others) ? old.ThemeId : null;
        var themes = Themes(settings).Where(theme => theme.Id != file.Id && theme.Id != replaced).Append(file).ToArray();
        others.Add(new GalleryTheme(entry.Id, file.Id, entry.Sha256, own));
        return With(settings, themes, others);
    }

    internal static DockSettings Uninstall(DockSettings settings, string entryId)
    {
        var records = Records(settings);
        if (records.FirstOrDefault(record => record.Id == entryId) is not { } gone) return settings;
        var others = records.Where(record => record.Id != entryId).ToList();
        if (!Removable(gone, others)) return With(settings, Themes(settings), others);
        var next = With(settings, Themes(settings).Where(theme => theme.Id != gone.ThemeId).ToArray(), others);
        return next.Style == gone.ThemeId ? next with { Style = ThemeStyles.Glass } : next;
    }

    private static bool Removable(GalleryTheme record, IReadOnlyList<GalleryTheme> others) =>
        record.Own && others.All(other => other.ThemeId != record.ThemeId);

    private static DockSettings With(DockSettings settings, IReadOnlyList<ThemeFile> themes, IEnumerable<GalleryTheme> records) =>
        settings with
        {
            CustomThemes = themes,
            ThemeGallery = (settings.ThemeGallery ?? new()) with
            {
                Installed = records.Where(record => themes.Any(theme => theme.Id == record.ThemeId)).ToArray()
            }
        };

    /// <summary>Refuses an answer that ended anywhere but on https, whatever redirected there.</summary>
    private sealed class HttpsOnly(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            var response = await base.SendAsync(request, cancellation);
            if (response.RequestMessage?.RequestUri is not { Scheme: "https" })
            {
                response.Dispose();
                throw new HttpRequestException("The answer did not come over https.");
            }
            return response;
        }
    }
}
