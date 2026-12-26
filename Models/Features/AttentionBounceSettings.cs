namespace Dockhaven.Models;

/// <summary>Settings of "Bounce when an app needs you". A missing record means the feature is off.</summary>
public sealed record AttentionBounceSettings
{
    public bool Enabled { get; init; }

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public AttentionBounceSettings Clean() => this;
}
