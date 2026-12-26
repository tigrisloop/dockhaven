using System.IO;
using System.Text.Json;

namespace Dockhaven.Services;

/// <summary>
/// The snippets, in a file of their own: their texts are private, so they are in no settings backup. The same JSON list is what
/// is imported and exported.
/// </summary>
internal sealed class SnippetStore(string? path = null)
{
    /// <summary>More than the rules can fill: a character takes up to six bytes here. So what is saved or exported is read again.</summary>
    internal const int MaxFileBytes = 16 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private IReadOnlyList<Snippet>? _all;

    internal static SnippetStore Shared { get; } = new();

    internal string FilePath { get; } = path ?? Path.Combine(DataFolder.Root, "snippets.json");

    internal event Action? Changed;

    internal IReadOnlyList<Snippet> All => _all ??= Load();

    private IReadOnlyList<Snippet> Load()
    {
        if (!File.Exists(FilePath)) return [];
        try
        {
            var (list, skipped) = Read(FilePath, []) ?? throw new JsonException("not a list of snippets");
            if (skipped > 0) UnreadableFile.Keep(FilePath);
            return list;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            UnreadableFile.Keep(FilePath, ex);
            return [];
        }
    }

    /// <summary>Adds to <paramref name="known"/> what of the file fits beside it. Null when the file is too large or not a list.</summary>
    private static (List<Snippet> All, int Skipped)? Read(string file, IReadOnlyList<Snippet> known)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > MaxFileBytes) return null;
        using var document = JsonDocument.Parse(stream);
        if (document.RootElement.ValueKind != JsonValueKind.Array) return null;
        var all = known.ToList();
        var skipped = 0;
        foreach (var entry in document.RootElement.EnumerateArray())
        {
            if (Text(entry, "keyword") is { } keyword && Text(entry, "text") is { } text
                && new Snippet(keyword, text) is var snippet && SnippetRules.Problem(snippet, all) is null) all.Add(snippet);
            else skipped++;
        }
        return (all, skipped);

        static string? Text(JsonElement entry, string name)
        {
            try
            {
                return entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out var value)
                    && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            }
            catch (InvalidOperationException) { return null; } // half of a surrogate pair: valid JSON, but no string
        }
    }

    /// <summary>False when the file could not be written; the list in use then stays as it was.</summary>
    internal bool Save(IReadOnlyList<Snippet> snippets)
    {
        _ = All; // a damaged file is copied aside before it is written over
        if (UnreadableFile.Holds(FilePath) || !Write(FilePath, snippets)) return false;
        _all = snippets.ToArray();
        Changed?.Invoke();
        return true;
    }

    internal bool Export(string file) => Write(file, All);

    /// <summary>Adds the snippets of a file beside the ones here: one that is here already stays. Null when the file cannot be used.</summary>
    internal (int Added, int Skipped)? Import(string file)
    {
        try
        {
            var before = All.Count;
            if (Read(file, All) is not var (all, skipped)) return null;
            if (all.Count > before && !Save(all)) return null;
            return (all.Count - before, skipped);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static bool Write(string file, IReadOnlyList<Snippet> snippets)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            var temporary = file + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(snippets, Json));
            File.Move(temporary, file, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Snippets were not written: " + ex.GetType().Name);
            return false;
        }
    }
}
