namespace Dockhaven.Models;

/// <summary>Settings of "Tiling". A missing record means the feature is off.</summary>
public sealed record TilingSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public TilingSettings Clean() => this;
}
