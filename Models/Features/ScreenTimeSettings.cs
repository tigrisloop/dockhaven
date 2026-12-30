namespace Dockhaven.Models;

/// <summary>Settings of "Screen time". A missing record means the feature is off. The limits are not here but in the feature's own
/// file: they name programs, and that never goes into a backup.</summary>
public sealed record ScreenTimeSettings
{
    public bool Enabled { get; init; }

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public ScreenTimeSettings Clean() => this;
}
