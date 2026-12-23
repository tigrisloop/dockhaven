namespace Dockhaven.Models;

/// <summary>Settings of "System monitor and alerts". A missing record means the feature is off.</summary>
public sealed record SystemMonitorSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public SystemMonitorSettings Clean() => this;
}
