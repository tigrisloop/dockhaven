namespace Dockhaven.Models;

/// <summary>Settings of "Preview files with Space". A missing record means the feature is off.</summary>
public sealed record QuickLookSettings(bool Enabled = false)
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public QuickLookSettings Clean() => this;
}
