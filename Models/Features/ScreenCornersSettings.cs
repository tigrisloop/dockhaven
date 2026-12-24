namespace Dockhaven.Models;

/// <summary>Settings of "Rounded screen corners". A missing record means the feature is off.</summary>
public sealed record ScreenCornersSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public ScreenCornersSettings Clean() => this;
}
