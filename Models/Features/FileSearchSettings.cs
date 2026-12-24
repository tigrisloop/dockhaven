namespace Dockhaven.Models;

/// <summary>Settings of "File search". A missing record means the feature is off.</summary>
public sealed record FileSearchSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public FileSearchSettings Clean() => this;
}
