namespace Dockhaven.Models;

/// <summary>Settings of "Window Tabs". A missing record means the feature is off.</summary>
public sealed record WindowTabsSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public WindowTabsSettings Clean() => this;
}
