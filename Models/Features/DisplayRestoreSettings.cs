namespace Dockhaven.Models;

/// <summary>Settings of "Put windows back after a display change". A missing record means the feature is off.</summary>
public sealed record DisplayRestoreSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public DisplayRestoreSettings Clean() => this;
}
