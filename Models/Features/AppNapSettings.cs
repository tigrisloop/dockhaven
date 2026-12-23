namespace Dockhaven.Models;

/// <summary>Settings of "Rest background apps". A missing record means the feature is off.</summary>
public sealed record AppNapSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public AppNapSettings Clean() => this;
}
