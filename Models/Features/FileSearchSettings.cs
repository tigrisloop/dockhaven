using System.IO;

namespace Dockhaven.Models;

/// <summary>
/// Settings of "File search". The search of the Windows index is on unless <see cref="Off"/>: it asks what Windows already
/// has and stores nothing. Everything, where the person runs it, is asked too unless <see cref="EverythingOff"/>. The excluded folders hold for every source of files in Quick Search. They are private: never in a backup.
/// </summary>
public sealed record FileSearchSettings
{
    internal const int MaxFolders = 100;
    private const int MaxPath = 1000;

    public bool Off { get; init; }

    /// <summary>Everything, where it runs, is asked for names too unless this is set.</summary>
    public bool EverythingOff { get; init; }

    /// <summary>Dockhaven's own list of file names (<c>FileNameIndex</c>). Off until the person turns it on; a restored backup does not switch it.</summary>
    public bool OwnIndex { get; init; }

    public IReadOnlyList<string> ExcludedFolders { get; init; } = [];

    /// <summary>True for an excluded folder and everything in it. Only the text of the path is compared.</summary>
    public bool Excludes(string path) => ExcludedFolders.Any(folder => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
        && (path.Length == folder.Length || Path.EndsInDirectorySeparator(folder) || path[folder.Length] == '\\'));

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public FileSearchSettings Clean()
    {
        var folders = (ExcludedFolders ?? []).Select(Folder).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxFolders).ToList();
        // The same record when nothing changed: a list is compared by reference.
        return ExcludedFolders is not null && folders.SequenceEqual(ExcludedFolders) ? this : this with { ExcludedFolders = folders };
    }

    /// <summary>A full folder path in one spelling, or null for what is none.</summary>
    private static string? Folder(string? path) =>
        string.IsNullOrWhiteSpace(path) || path.Length > MaxPath || path.Any(char.IsControl) || !Path.IsPathFullyQualified(path)
            ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
