using System.Text.RegularExpressions;
using Dockhaven.Services;

namespace Dockhaven.Models;

/// <summary>A theme the gallery installed: the entry of the index, the custom theme it became, the hash of the file it came from
/// and whether the gallery may delete that theme (not one the person already had).</summary>
public sealed record GalleryTheme(string Id = "", string ThemeId = "", string Sha256 = "", bool Own = false);

/// <summary>Settings of "Theme gallery". A missing record, or an empty address, means nothing is asked of the network.</summary>
public sealed record ThemeGallerySettings
{
    /// <summary>The https address of the gallery's index. Only ever typed on this PC: it is in no backup and no restore sets it.</summary>
    public string Address { get; init; } = "";
    public IReadOnlyList<GalleryTheme>? Installed { get; init; }

    private static readonly Regex ThemeIdForm = new(@"\Acustom-[0-9a-f]{8}\z", RegexOptions.CultureInvariant);
    private static readonly Regex HashForm = new(@"\A[0-9a-f]{64}\z", RegexOptions.CultureInvariant);

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public ThemeGallerySettings Clean()
    {
        var installed = Installed?.Where(record => record is not null && ThemeGallery.IsEntryId(record.Id)
                && record.ThemeId is not null && ThemeIdForm.IsMatch(record.ThemeId) && record.Sha256 is not null && HashForm.IsMatch(record.Sha256))
            .DistinctBy(record => record.Id).Take(ThemeGallery.MaxEntries).ToArray();
        // The same list when nothing was dropped: records compare lists by reference.
        return this with
        {
            Address = ThemeGallery.AddressOf(Address) is null ? "" : Address.Trim(),
            Installed = installed?.Length == Installed?.Count ? Installed : installed
        };
    }

    /// <summary>Forgets what the gallery wrote down about a theme that was removed by hand.</summary>
    internal ThemeGallerySettings Without(string themeId) =>
        Installed?.Any(record => record.ThemeId == themeId) == true
            ? this with { Installed = Installed.Where(record => record.ThemeId != themeId).ToArray() }
            : this;
}
