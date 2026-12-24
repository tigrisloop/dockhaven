namespace Dockhaven.Models;

/// <summary>Settings of "Settings sync folder". A missing record means the feature is off.</summary>
public sealed record SettingsSyncSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public SettingsSyncSettings Clean() => this;
}
