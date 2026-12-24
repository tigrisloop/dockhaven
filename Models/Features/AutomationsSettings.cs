namespace Dockhaven.Models;

/// <summary>Settings of "Automations". A missing record means the feature is off.</summary>
public sealed record AutomationsSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public AutomationsSettings Clean() => this;
}
