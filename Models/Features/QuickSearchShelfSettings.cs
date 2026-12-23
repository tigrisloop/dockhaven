namespace Dockhaven.Models;

/// <summary>Settings of "Quick Search pins and history". A missing record means the feature is off.</summary>
public sealed record QuickSearchShelfSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public QuickSearchShelfSettings Clean() => this;
}
