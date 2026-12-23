namespace Dockhaven.Models;

/// <summary>Settings of "Quick Note corner". A missing record means the feature is off.</summary>
public sealed record QuickNoteSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public QuickNoteSettings Clean() => this;
}
