using System.IO;
using System.Text.Json;

namespace Dockhaven.Services;

/// <summary>
/// The recent searches: a file of its own, written only while the switch is on and only when a result was opened. What a person
/// searches for is private: it is never in a backup, a log or a report, and it goes with Reset settings.
/// </summary>
internal sealed class QuickSearchHistory(Func<string> file, Func<bool> on)
{
    internal const int Max = 10;
    internal const int MaxLength = 200;

    internal static QuickSearchHistory Shared { get; } = new(
        () => Path.Combine(Dockhaven.App.DataDirectory, "quick-search-history.json"),
        () => (System.Windows.Application.Current as App)?.FeaturePreferences.Current.QuickSearchShelf?.KeepHistory == true);

    /// <summary>Newest first. Empty while off, and for a file that cannot be read.</summary>
    internal IReadOnlyList<string> Recent()
    {
        if (!on()) return [];
        try
        {
            var path = file();
            if (!File.Exists(path)) return [];
            return [.. (JsonSerializer.Deserialize<string?[]>(File.ReadAllText(path)) ?? [])
                .OfType<string>().Where(query => query.Length is > 0 and <= MaxLength).Take(Max)];
        }
        // Not kept aside as a damaged settings file is: a copy would be private text that nothing shows.
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    internal void Add(string query)
    {
        query = query.Trim();
        if (!on() || query.Length is 0 or > MaxLength) return;
        var recent = Recent().Where(old => !old.Equals(query, StringComparison.CurrentCultureIgnoreCase)).Prepend(query).Take(Max).ToList();
        try
        {
            var path = file();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(recent));
            File.Move(path + ".tmp", path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Removes the file, on or off. False when it could not be removed.</summary>
    internal bool Clear()
    {
        try
        {
            var path = file();
            File.Delete(path);
            File.Delete(path + ".tmp");
            return true;
        }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
