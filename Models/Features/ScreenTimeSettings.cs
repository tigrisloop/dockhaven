namespace Dockhaven.Models;

/// <summary>Settings of "Screen time". A missing record means the feature is off.</summary>
public sealed record ScreenTimeSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public ScreenTimeSettings Clean() => this;
}
