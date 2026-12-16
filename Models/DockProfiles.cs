namespace Dockhaven.Models;

/// <summary>A named set of the dock's own pinned shortcuts (Windows taskbar pins are shared by every profile).</summary>
public sealed record DockProfile(string Name, IReadOnlyList<DockShortcut>? Shortcuts = null);

/// <summary>When a profile applies by itself. Kind: "display" (a display's stable key), "wifi" (the network name) or "time" ("HH:mm-HH:mm", may cross midnight).</summary>
public sealed record ProfileRule(string Profile, string Kind, string Value);

/// <summary>Smart Dock Profiles. Off by default. <see cref="Active"/> is the profile whose pins are on the dock now.</summary>
public sealed record DockProfileSettings(
    bool Enabled = false,
    string Active = "",
    IReadOnlyList<DockProfile>? Profiles = null,
    IReadOnlyList<ProfileRule>? Rules = null,
    string LastAuto = "");
