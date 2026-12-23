namespace Dockhaven.Models;

/// <summary>Settings of "Window commands". A missing record means the feature is off.</summary>
public sealed record WindowCommandsSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public WindowCommandsSettings Clean() => this;
}
