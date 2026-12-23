namespace Dockhaven.Models;

/// <summary>Settings of "Presenter tools". A missing record means the feature is off.</summary>
public sealed record PresenterSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public PresenterSettings Clean() => this;
}
