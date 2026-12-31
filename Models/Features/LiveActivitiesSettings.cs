namespace Dockhaven.Models;

/// <summary>
/// Settings of "Live activities in the island". The island's switch is <see cref="DockSettings.Island"/>, which older files
/// already have. The sources that watch folders have switches of their own, off at first.
/// </summary>
public sealed record LiveActivitiesSettings
{
    /// <summary>Claude Code sessions at work get a card.</summary>
    public bool ClaudeCode { get; init; }

    /// <summary>Unfinished files growing in the Downloads folder get a card.</summary>
    public bool Downloads { get; init; }

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public LiveActivitiesSettings Clean() => this;
}
