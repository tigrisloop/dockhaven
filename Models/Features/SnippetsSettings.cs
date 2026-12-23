namespace Dockhaven.Models;

/// <summary>Settings of "Text snippets". A missing record means the feature is off.</summary>
public sealed record SnippetsSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public SnippetsSettings Clean() => this;
}
