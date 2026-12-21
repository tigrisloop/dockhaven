using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Dockhaven.Services;

/// <summary>
/// Today's glasses of water and cups of coffee or tea, one counter per drink. Kept in its own small file in the data folder (not in the
/// settings, so a backup never carries it); the file names the day, so a new day starts at zero by itself.
/// </summary>
internal static class DrinkCounts
{
    private sealed record Day(string Date, Dictionary<string, int> Counts);

    private static string FilePath => Path.Combine(DataFolder.Root, "drink-counts.json");

    internal static int Get(string drink, DateTime today) => Read(today).Counts.GetValueOrDefault(drink);

    internal static int Add(string drink, int delta, DateTime today)
    {
        var day = Read(today);
        var value = Math.Clamp(day.Counts.GetValueOrDefault(drink) + delta, 0, 99);
        day.Counts[drink] = value;
        try
        {
            Directory.CreateDirectory(DataFolder.Root);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(day));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write($"Drink counts: {ex.Message}"); }
        return value;
    }

    private static Day Read(DateTime today)
    {
        var key = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<Day>(File.ReadAllText(FilePath)) is { Counts: not null } saved && saved.Date == key)
                return Valid(saved);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new Day(key, []);
    }

    /// <summary>A damaged or hand-edited file may hold a negative or huge count or odd names: counts go back into 0-99, names are kept short, the list is capped.</summary>
    internal static Dictionary<string, int> Valid(Dictionary<string, int> counts) =>
        counts.Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && pair.Key.Length <= 24).Take(8)
            .ToDictionary(pair => pair.Key, pair => Math.Clamp(pair.Value, 0, 99));

    private static Day Valid(Day day) => new(day.Date, Valid(day.Counts));

    /// <summary>True from the "no reminders after" time until 06:00 the next morning. A time that does not parse never silences.</summary>
    internal static bool IsQuiet(DateTime now, string? after)
    {
        if (!TimeSpan.TryParseExact((after ?? "").Trim(), @"h\:mm", CultureInfo.InvariantCulture, out var from)) return false;
        var time = now.TimeOfDay;
        return time >= from || time < TimeSpan.FromHours(6);
    }

    /// <summary>The coffee or tea a setting names; anything else is coffee.</summary>
    internal static string Drink(string? value) => value == "tea" ? "tea" : "coffee";
}
