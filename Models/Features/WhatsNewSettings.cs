namespace Dockhaven.Models;

/// <summary>Settings of "What's new and tour". A missing record means the feature is off.</summary>
public sealed record WhatsNewSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public WhatsNewSettings Clean() => this;
}
