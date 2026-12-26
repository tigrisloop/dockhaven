namespace Dockhaven.Models;

/// <summary>
/// Hot corners. Each corner holds an action id ("none", "launcher", "showdesktop", "overview", "quicksearch", "desktops", "quicknote", "lock").
/// <see cref="OffDisplays"/> holds the stable keys of displays where the corners are switched off (all others are on).
/// </summary>
public sealed record HotCornerSettings(
    bool Enabled = false,
    int DelayMs = 400,
    string TopLeft = "none",
    string TopRight = "none",
    string BottomLeft = "none",
    string BottomRight = "none",
    IReadOnlyList<string>? OffDisplays = null)
{
    public static readonly string[] Actions = ["none", "launcher", "showdesktop", "overview", "quicksearch", "desktops", "quicknote", "lock"];
    public static readonly int[] Delays = [200, 400, 600, 1000];

    /// <summary>Settings from a file are untrusted: unknown actions become "none" and the delay is kept in range.</summary>
    public HotCornerSettings Clean() => this with
    {
        DelayMs = Math.Clamp(DelayMs, 100, 3000),
        TopLeft = Known(TopLeft), TopRight = Known(TopRight), BottomLeft = Known(BottomLeft), BottomRight = Known(BottomRight),
        OffDisplays = OffDisplays?.Where(key => !string.IsNullOrWhiteSpace(key) && key.Length < 400).Distinct().Take(16).ToList()
    };

    private static string Known(string? action) => action is not null && Actions.Contains(action) ? action : "none";
}
