namespace Dockhaven.Models;

/// <summary>Settings of "Mouse tools". A missing record means the feature is off.</summary>
public sealed record MouseToolsSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public MouseToolsSettings Clean() => this;
}
