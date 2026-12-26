namespace Dockhaven.Models;

/// <summary>Settings of "Rounded screen corners". A missing record means the feature is off.</summary>
public sealed record ScreenCornersSettings
{
    public bool Enabled { get; init; }
    /// <summary>The radius in WPF units (each display scales it by its DPI).</summary>
    public int Radius { get; init; } = 10;

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public ScreenCornersSettings Clean() => this with { Radius = Math.Clamp(Radius, 1, 100) };
}
