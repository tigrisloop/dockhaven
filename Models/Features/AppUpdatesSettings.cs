namespace Dockhaven.Models;

/// <summary>Settings of "App updates". A missing record means the feature is off.</summary>
public sealed record AppUpdatesSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public AppUpdatesSettings Clean() => this;
}
