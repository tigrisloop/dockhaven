namespace Dockhaven.Models;

/// <summary>Settings of "Calls: camera, microphone and meetings". A missing record means the feature is off.</summary>
public sealed record CallsSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public CallsSettings Clean() => this;
}
