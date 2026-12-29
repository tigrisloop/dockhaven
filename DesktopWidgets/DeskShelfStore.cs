using System.IO;
using System.Text.Json;
using System.Windows;
using Dockhaven.Services;

namespace Dockhaven.DesktopWidgets;

/// <summary>A shortcut on a shelf. Removing it forgets the shortcut; what it points to is never touched.</summary>
public sealed class ShelfLink
{
    public string Name { get; set; } = "";
    public string Target { get; set; } = "";
}

/// <summary>Where a shelf is on one display: DIPs from the top left of its work area, so a change of scaling keeps the look.</summary>
public sealed record ShelfPlace(double X, double Y, double Width, double Height);

/// <summary>A shelf: shortcuts and live folder views, and a rule that chooses which files of the views it shows.</summary>
public sealed class Shelf
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public bool Rolled { get; set; }

    /// <summary>The key of the display the shelf lives on.</summary>
    public string Display { get; set; } = "";

    /// <summary>Its place on every display it has been on, by the display's key: kept while that display is away.</summary>
    public Dictionary<string, ShelfPlace> Places { get; set; } = new();
    public List<ShelfLink> Links { get; set; } = [];
    public List<string> FolderViews { get; set; } = [];

    /// <summary>The rule: the extensions the folder views show (none: everything).</summary>
    public List<string> Extensions { get; set; } = [];
}

public sealed class ShelfLayout
{
    public List<Shelf> Shelves { get; set; } = [];
}

/// <summary>A connected display as the shelves see it: its key, work area in pixels and scaling (1.5 = 150 %).</summary>
internal sealed record ShelfScreen(string Key, Rect Work, double Scale, bool Primary);

/// <summary>
/// The shelves live in their own file, desktop-shelves.json. A damaged one is kept aside, one that cannot be read or was just
/// restored is not saved over. A display's places stay in it while that display is away.
/// </summary>
internal static class DeskShelfStore
{
    internal const int MaxShelves = 50, MaxLinks = 500, MaxViews = 20, MaxPlaces = 32, MaxName = 100;
    internal const double MinWidth = 120, MinHeight = 80, MaxSide = 4000;
    private const double MaxOffset = 100_000, Gap = 16;
    private static readonly ShelfPlace NewPlace = new(24, 24, 320, 240);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static string FilePath => Path.Combine(Dockhaven.App.DataDirectory, "desktop-shelves.json");

    public static ShelfLayout Load(string? path = null)
    {
        path ??= FilePath;
        try
        {
            if (!File.Exists(path)) return new ShelfLayout();
            if (Parse(File.ReadAllText(path)) is { } layout) return layout;
            UnreadableFile.Keep(path);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            UnreadableFile.Keep(path, ex);
        }
        return new ShelfLayout();
    }

    internal static ShelfLayout? Parse(string json) => JsonSerializer.Deserialize<ShelfLayout>(json, Json) is { } layout ? Clean(layout) : null;

    public static bool Save(ShelfLayout layout, string? path = null)
    {
        path ??= FilePath;
        if (RestoredFiles.Keeps(path) || UnreadableFile.Holds(path)) return true;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(layout, Json));
            File.Move(temp, path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Desktop shelves could not be saved: " + ex.GetType().Name);
            return false;
        }
        return true;
    }

    /// <summary>A file is untrusted: nulls, doubles, what a dock would not open and sizes out of range are put right.</summary>
    private static ShelfLayout Clean(ShelfLayout layout)
    {
        layout.Shelves = (layout.Shelves ?? []).Where(shelf => shelf is not null).Take(MaxShelves).ToList();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var shelf in layout.Shelves)
        {
            if (string.IsNullOrWhiteSpace(shelf.Id) || !ids.Add(shelf.Id)) ids.Add(shelf.Id = Guid.NewGuid().ToString("N"));
            shelf.Name = CleanName(shelf.Name);
            shelf.Display ??= "";
            shelf.Places = (shelf.Places ?? []).Where(pair => pair.Key.Length > 0 && pair.Value is not null).Take(MaxPlaces)
                .ToDictionary(pair => pair.Key, pair => new ShelfPlace(
                    Math.Clamp(pair.Value.X, -MaxOffset, MaxOffset), Math.Clamp(pair.Value.Y, -MaxOffset, MaxOffset),
                    Math.Clamp(pair.Value.Width, MinWidth, MaxSide), Math.Clamp(pair.Value.Height, MinHeight, MaxSide)));
            shelf.Links = (shelf.Links ?? []).Where(link => link is not null && ShortcutPolicy.Allowed(link.Target))
                .DistinctBy(link => link.Target, StringComparer.OrdinalIgnoreCase).Take(MaxLinks).ToList();
            foreach (var link in shelf.Links) link.Name = CleanName(link.Name);
            shelf.FolderViews = (shelf.FolderViews ?? []).Where(ShortcutPolicy.IsLocalFullPath)
                .Select(Path.TrimEndingDirectorySeparator).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxViews).ToList();
            shelf.Extensions = DeskShelfRules.Extensions(shelf.Extensions);
        }
        return layout;
    }

    internal static string CleanName(string? text) => new((text ?? "").Where(c => !char.IsControl(c)).Take(MaxName).ToArray());

    /// <summary>
    /// The display a shelf shows on and its rectangle in pixels: its own display, or the primary one while that is away. It is
    /// kept inside the work area; what is saved does not change. A rolled-up shelf takes <paramref name="rolledHeight"/> instead
    /// of its own height. Null when no display is connected.
    /// </summary>
    internal static (ShelfScreen Screen, Rect Pixels)? Place(Shelf shelf, IReadOnlyList<ShelfScreen> screens, double? rolledHeight = null)
    {
        var screen = screens.FirstOrDefault(s => s.Key == shelf.Display) ?? screens.FirstOrDefault(s => s.Primary) ?? screens.FirstOrDefault();
        if (screen is null) return null;
        var place = Shown(shelf, screen);
        var work = screen.Work;
        var width = Math.Min(Math.Round(place.Width * screen.Scale), work.Width);
        var height = Math.Min(Math.Round((rolledHeight ?? place.Height) * screen.Scale), work.Height);
        var x = Math.Clamp(work.X + Math.Round(place.X * screen.Scale), work.X, work.Right - width);
        var y = Math.Clamp(work.Y + Math.Round(place.Y * screen.Scale), work.Y, work.Bottom - height);
        return (screen, new Rect(x, y, width, height));
    }

    /// <summary>The saved place a shelf has on a display, whole: not cut down to what fits there now.</summary>
    internal static ShelfPlace Shown(Shelf shelf, ShelfScreen screen) =>
        shelf.Places.GetValueOrDefault(screen.Key) ?? shelf.Places.GetValueOrDefault(shelf.Display) ?? NewPlace;

    /// <summary>
    /// Where a new shelf goes on a display (DIPs): column by column, the first spot no shelf covers. On a full display they
    /// are stepped from the corner, so that none hides another completely.
    /// </summary>
    internal static ShelfPlace FreeSpot(ShelfLayout layout, ShelfScreen screen)
    {
        var (width, height) = (screen.Work.Width / screen.Scale, screen.Work.Height / screen.Scale);
        var taken = layout.Shelves.Select(shelf => shelf.Places.GetValueOrDefault(screen.Key)).OfType<ShelfPlace>()
            .Select(place => new Rect(place.X, place.Y, place.Width, place.Height)).ToList();
        for (var x = NewPlace.X; x + NewPlace.Width <= width; x += NewPlace.Width + Gap)
            for (var y = NewPlace.Y; y + NewPlace.Height <= height; y += NewPlace.Height + Gap)
                if (!taken.Any(rect => rect.IntersectsWith(new Rect(x, y, NewPlace.Width, NewPlace.Height))))
                    return NewPlace with { X = x, Y = y };
        var step = NewPlace.X * (1 + layout.Shelves.Count % 8);
        return NewPlace with { X = step, Y = step };
    }

    /// <summary>
    /// The person moved or sized a shelf. It lives on that display from now on, unless its own display is away: then the move
    /// is remembered for this display only, and the shelf goes back when its own one returns.
    /// </summary>
    internal static void Moved(Shelf shelf, ShelfScreen screen, Rect pixels, IReadOnlyList<ShelfScreen> screens)
    {
        shelf.Places[screen.Key] = new ShelfPlace((pixels.X - screen.Work.X) / screen.Scale, (pixels.Y - screen.Work.Y) / screen.Scale,
            pixels.Width / screen.Scale, pixels.Height / screen.Scale);
        if (shelf.Display.Length == 0 || screens.Any(s => s.Key == shelf.Display)) shelf.Display = screen.Key;
    }
}
