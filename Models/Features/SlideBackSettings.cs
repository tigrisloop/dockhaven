namespace Dockhaven.Models;

/// <summary>Settings of "Keep windows inside the screen". A missing record means the feature is off.</summary>
public sealed record SlideBackSettings
{
    public bool Enabled { get; init; }

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public SlideBackSettings Clean() => this;
}
