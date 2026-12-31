using System.IO;

namespace Dockhaven.Models;

/// <summary>Settings of "Settings sync folder". A missing record means the feature is off. The folder stays on this PC.</summary>
public sealed record SettingsSyncSettings
{
    public bool Enabled { get; init; }

    /// <summary>The folder the person picked: on a drive, or a share of a NAS.</summary>
    public string? Folder { get; init; }

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public SettingsSyncSettings Clean() =>
        Folder is null || Folder.Length <= 1000 && !Folder.Any(char.IsControl) && Path.IsPathFullyQualified(Folder) ? this : this with { Folder = null };
}
