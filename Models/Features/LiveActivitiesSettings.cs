namespace Dockhaven.Models;

/// <summary>
/// Settings of "Live activities in the island". The switch is <see cref="DockSettings.Island"/>, which older files already have;
/// this record holds nothing yet.
/// </summary>
public sealed record LiveActivitiesSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public LiveActivitiesSettings Clean() => this;
}
