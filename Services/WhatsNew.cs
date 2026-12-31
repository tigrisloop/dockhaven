using System.IO;

namespace Dockhaven.Services;

/// <summary>
/// Who sees the tour (a new user) and who the What's new page (after an update), once. The state is a small file of its own, so no
/// backup, sync or restore carries it: the version last shown, or "tour" while a new user has not been shown the tour yet.
/// </summary>
internal static class WhatsNew
{
    internal enum Page { None, Tour, News }

    /// <summary>The release the highlights in <see cref="WhatsNewWindow"/> were written for. Change it with them.</summary>
    internal static readonly Version Highlights = new(1, 2, 1);

    internal const string FileName = "seen-version.txt";
    private const string TourPending = "tour";

    internal static Page Pick(string? seen, bool savedSettings) => seen switch
    {
        null => savedSettings ? Page.News : Page.Tour,
        TourPending => Page.Tour,
        _ => Version.TryParse(seen, out var version) && version < Highlights ? Page.News : Page.None
    };

    /// <summary>
    /// What is due. The first call must come before anything saves settings: no saved settings mean a new user, and that is written down.
    /// A state that cannot be read or written shows nothing, so no window keeps coming back.
    /// </summary>
    internal static Page Check(string folder)
    {
        try
        {
            var seen = Read(folder);
            var due = Pick(seen, SettingsBackup.Files.Any(name => File.Exists(Path.Combine(folder, name))));
            if (seen is null && due == Page.Tour) Write(folder, TourPending);
            return due;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Page.None; }
    }

    /// <summary>
    /// Stores, then shows: a dock that ends with the window open has shown it. A window that comes by itself stays away when that
    /// cannot be stored, or it would return at every start; one the person asks for opens anyway.
    /// </summary>
    internal static void Open(string folder, Page page, Version current, bool byItself, Action show)
    {
        if (Remember(folder, page, current) || !byItself) show();
    }

    /// <summary>
    /// A window is shown: it does not come back by itself. The other one stays due, so opening one from About does not use it up.
    /// False when the state could not be stored.
    /// </summary>
    internal static bool Remember(string folder, Page shown, Version current)
    {
        try
        {
            var seen = Read(folder);
            var due = Pick(seen, savedSettings: true);
            if (due != Page.None && due != shown || Version.TryParse(seen, out var newer) && newer > current) return true;
            Write(folder, current.ToString(3));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"Could not remember What's new: {ex.GetType().Name}.");
            return false;
        }
    }

    /// <summary>One look of the waiting timer: true when it can stop, because the window is shown or nothing is due any more.</summary>
    internal static bool Offer(Func<Page> due, Func<bool> busy, Action<Page> show)
    {
        var page = due();
        if (page == Page.None) return true;
        if (busy()) return false;
        show(page);
        return true;
    }

    private static string? Read(string folder)
    {
        var path = Path.Combine(folder, FileName);
        return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
    }

    private static void Write(string folder, string value)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, FileName), value);
    }
}
