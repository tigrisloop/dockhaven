namespace Dockhaven.Models;

public sealed record TrackedWindow(nint Handle, string Title, string? ExecutablePath, bool HasNotification = false, string? AppId = null)
{
    internal bool IsBrowserApp => Services.InstalledApp.IsBrowserApp(ExecutablePath, AppId);
    internal string? DockTarget => IsBrowserApp ? Services.InstalledApp.ShellPrefix + AppId : ExecutablePath;

    internal bool MatchesTarget(string target) =>
        string.Equals(DockTarget, target, StringComparison.OrdinalIgnoreCase) ||
        (AppId is not null && Services.InstalledApp.IsShellTarget(target) &&
         target.AsSpan(Services.InstalledApp.ShellPrefix.Length).Equals(AppId, StringComparison.OrdinalIgnoreCase));
}
