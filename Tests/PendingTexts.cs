using System.IO;
using System.Reflection;
using System.Text.Json;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>LOCAL HELPER, NEVER COMMIT. Loads tools/pending-strings/*.json into UiText for this test run, so renders show the real new texts.</summary>
internal static class PendingTexts
{
    /// <summary>Switches UiText to the language ("en", "tr" or "ar") with the pending texts added. Call it before building the UI you render.</summary>
    internal static void Use(string code)
    {
        const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root!, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        UiText.Current.SetLanguage(code switch { "tr" => AppLanguage.Turkish, "ar" => AppLanguage.Arabic, _ => AppLanguage.English });
        var entries = (Dictionary<string, string>)typeof(UiText).GetField("Entries", hidden)!.GetValue(null)!;
        var overlayField = typeof(UiText).GetField("_overlay", hidden)!;
        var overlay = new Dictionary<string, string>((IReadOnlyDictionary<string, string>?)overlayField.GetValue(UiText.Current) ?? new Dictionary<string, string>());
        var folder = Path.Combine(root!, "tools", "pending-strings");
        foreach (var file in Directory.Exists(folder) ? Directory.GetFiles(folder, "*.json") : [])
            foreach (var (key, texts) in JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(file))!)
            {
                var name = System.Text.RegularExpressions.Regex.Replace(key, @"\.(zero|one|two|few|many|other)$", "_$1");
                entries[name] = texts["en"];
                if (code != "en") overlay[name] = texts[code];
            }
        if (code != "en") overlayField.SetValue(UiText.Current, overlay);
    }
}
