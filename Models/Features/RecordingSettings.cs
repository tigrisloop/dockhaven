namespace Dockhaven.Models;

/// <summary>Settings of "Screen recording". A missing record means the feature is off.</summary>
public sealed record RecordingSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public RecordingSettings Clean() => this;
}
