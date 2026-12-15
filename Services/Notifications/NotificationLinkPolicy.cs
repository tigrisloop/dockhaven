namespace Dockhaven.Services.Notifications;

/// <summary>
/// A notification can carry a protocol link that Dockhaven opens when it is clicked. Chat, mail and browser links are fine; a few
/// Windows and Office protocols run diagnostics, install packages or open remote files, so a notification may not start them.
/// </summary>
internal static class NotificationLinkPolicy
{
    private const int MaxLength = 2048;

    private static readonly HashSet<string> Refused = new(StringComparer.OrdinalIgnoreCase)
    {
        "file", "javascript", "vbscript", "data", "shell", "ms-msdt", "msdt", "search-ms", "search", "ms-appinstaller", "ms-officecmd",
        "ms-word", "ms-excel", "ms-powerpoint", "ms-access", "ms-visio", "ms-project", "ms-publisher", "ms-spd", "ms-infopath",
        "ms-cxh", "ms-cxh-full", "ms-gamebar", "ms-gamingoverlay", "ldap", "ldaps", "ftp", "jar", "mhtml", "ms-its", "its", "res"
    };

    internal static bool IsSafe(string? link) =>
        !string.IsNullOrWhiteSpace(link) && link.Length <= MaxLength &&
        Uri.TryCreate(link, UriKind.Absolute, out var uri) && !uri.IsFile && !uri.IsUnc &&
        uri.Scheme.Length > 1 && !Refused.Contains(uri.Scheme);
}
