namespace Dockhaven.Models;

/// <summary>
/// Settings of "Shortcut sheet". A missing record means the feature is off. <paramref name="Key"/> is the key to hold:
/// "win" (either Windows key) or "rctrl"; <paramref name="HoldMs"/> is how long.
/// </summary>
public sealed record ShortcutSheetSettings(bool Enabled = false, string Key = "win", int HoldMs = 600)
{
    public const string WindowsKey = "win", RightCtrl = "rctrl";

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public ShortcutSheetSettings Clean() => this with { Key = Key == RightCtrl ? RightCtrl : WindowsKey, HoldMs = Math.Clamp(HoldMs, 300, 3000) };
}
