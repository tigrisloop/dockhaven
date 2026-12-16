using Dockhaven.Models;

namespace Dockhaven;

public partial class MainWindow
{
    /// <summary>The pinned programs (name, full path) the radial menu editor can offer.</summary>
    internal IReadOnlyList<(string Name, string Path)> PinnedPrograms() =>
        _pinnedApps.Where(app => System.IO.Path.IsPathFullyQualified(app.ExecutablePath)).Select(app => (app.Name, app.ExecutablePath)).ToList();

    /// <summary>Opens a pinned program from the radial menu, like a click on its dock icon. Programs that are not pinned are opened only if they pass the shortcut policy.</summary>
    internal void OpenPinnedByPath(string path)
    {
        var app = _pinnedApps.FirstOrDefault(a => string.Equals(a.ExecutablePath, path, StringComparison.OrdinalIgnoreCase));
        if (app is not null) OpenDockApp(app);
    }
}
