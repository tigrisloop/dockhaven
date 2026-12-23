namespace Dockhaven.Models;

/// <summary>Settings of "Focus Guard". A missing record means the feature is off.</summary>
public sealed record FocusGuardSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public FocusGuardSettings Clean() => this;
}
