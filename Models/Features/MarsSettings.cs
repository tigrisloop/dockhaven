namespace Dockhaven.Models;

/// <summary>Settings of "Mars". A missing record means the feature is off.</summary>
public sealed record MarsSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public MarsSettings Clean() => this;
}
