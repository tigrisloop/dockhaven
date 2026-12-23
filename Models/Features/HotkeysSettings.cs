namespace Dockhaven.Models;

/// <summary>Settings of "Shortcuts". A missing record means the feature is off.</summary>
public sealed record HotkeysSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public HotkeysSettings Clean() => this;
}
