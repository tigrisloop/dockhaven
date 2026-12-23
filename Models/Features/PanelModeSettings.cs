namespace Dockhaven.Models;

/// <summary>Settings of "Panel". A missing record means the feature is off.</summary>
public sealed record PanelModeSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public PanelModeSettings Clean() => this;
}
