namespace Dockhaven.Models;

/// <summary>Settings of "Desktop Shelves". A missing record means the feature is off.</summary>
public sealed record DeskShelvesSettings
{
    public bool Enabled { get; init; }

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public DeskShelvesSettings Clean() => this;
}
