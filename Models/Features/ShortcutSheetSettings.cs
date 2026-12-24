namespace Dockhaven.Models;

/// <summary>Settings of "Shortcut sheet". A missing record means the feature is off.</summary>
public sealed record ShortcutSheetSettings
{
    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public ShortcutSheetSettings Clean() => this;
}
