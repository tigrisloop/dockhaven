namespace Dockhaven.Models;

/// <summary>
/// Settings of "Order results by use". On unless turned off: the app screen has counted and ordered by use since before this
/// switch, so a file without the record keeps doing that.
/// </summary>
public sealed record UsageRankingSettings
{
    public bool Off { get; init; }

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public UsageRankingSettings Clean() => this;
}
