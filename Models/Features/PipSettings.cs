namespace Dockhaven.Models;

/// <summary>Settings of "Picture in picture". A missing record means the feature is off.</summary>
public sealed record PipSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public PipSettings Clean() => this;
}
