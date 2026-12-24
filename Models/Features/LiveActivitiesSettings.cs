namespace Dockhaven.Models;

/// <summary>Settings of "Live activities in the island". A missing record means the feature is off.</summary>
public sealed record LiveActivitiesSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public LiveActivitiesSettings Clean() => this;
}
