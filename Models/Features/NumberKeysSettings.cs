namespace Dockhaven.Models;

/// <summary>Settings of "Number keys for dock items". A missing record means the feature is off.</summary>
public sealed record NumberKeysSettings(bool Enabled = false)
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public NumberKeysSettings Clean() => this;
}
