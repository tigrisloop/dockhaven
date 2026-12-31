namespace Dockhaven.Models;

/// <summary>Settings of "Music visualizer". A missing record means the feature is off.</summary>
public sealed record VisualizerSettings(bool Enabled = false)
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public VisualizerSettings Clean() => this;
}
