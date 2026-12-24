namespace Dockhaven.Models;

/// <summary>Settings of "Screenshot history". A missing record means the feature is off.</summary>
public sealed record CaptureHistorySettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public CaptureHistorySettings Clean() => this;
}
