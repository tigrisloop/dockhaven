namespace Dockhaven.Models;

/// <summary>Settings of "Theme gallery". A missing record means the feature is off.</summary>
public sealed record ThemeGallerySettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public ThemeGallerySettings Clean() => this;
}
