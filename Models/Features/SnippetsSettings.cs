namespace Dockhaven.Models;

/// <summary>Settings of "Text snippets". A missing record means the feature is off. The snippets have a file of their own.</summary>
public sealed record SnippetsSettings
{
    internal const int MaxExcluded = 2000;

    public bool Enabled { get; init; }

    /// <summary>EXE names separated by commas, as in the clipboard widget.</summary>
    public string ExcludedApps { get; init; } = "";

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public SnippetsSettings Clean() => this with { ExcludedApps = ExcludedApps is null ? "" : ExcludedApps.Length > MaxExcluded ? ExcludedApps[..MaxExcluded] : ExcludedApps };
}
