namespace Dockhaven.Models;

/// <summary>Settings of "Click the wallpaper to show the desktop". A missing record means the feature is off.</summary>
public sealed record DesktopRevealSettings
{
    public bool Enabled { get; init; }

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public DesktopRevealSettings Clean() => this;
}
