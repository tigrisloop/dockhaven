namespace Dockhaven.Models;

/// <summary>Settings of "Capture Studio". A missing record means the feature is off.</summary>
public sealed record CaptureSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public CaptureSettings Clean() => this;
}
