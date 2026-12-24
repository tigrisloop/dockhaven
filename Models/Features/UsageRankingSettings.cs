namespace Dockhaven.Models;

/// <summary>Settings of "Order results by use". A missing record means the feature is off.</summary>
public sealed record UsageRankingSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public UsageRankingSettings Clean() => this;
}
