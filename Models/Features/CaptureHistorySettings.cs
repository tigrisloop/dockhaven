namespace Dockhaven.Models;

/// <summary>Settings of "Screenshot history". A missing record means the feature is off.</summary>
public sealed record CaptureHistorySettings
{
    /// <summary>Keep the captures the person saves, copies or pins, and their text.</summary>
    public bool Enabled { get; init; }

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public CaptureHistorySettings Clean() => this;
}
