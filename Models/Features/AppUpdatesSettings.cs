namespace Dockhaven.Models;

/// <summary>Settings of "App updates". A missing record means the weekly check is off.</summary>
public sealed record AppUpdatesSettings
{
    /// <summary>Once a week, say how many apps have updates. It never installs.</summary>
    public bool Weekly { get; init; }

    /// <summary>When the weekly check last ran (UTC).</summary>
    public DateTime? LastCheck { get; init; }

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public AppUpdatesSettings Clean() => this; // any date is fine: one in the future counts as due
}
