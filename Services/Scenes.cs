namespace Dockhaven.Services;

/// <summary>Dockhaven's own animated wallpapers (WebGL scenes). Filled in with the scene pages.</summary>
internal static class Scenes
{
    internal static readonly string[] Ids = [];
    internal static bool Exists(string id) => Ids.Contains(id, StringComparer.Ordinal);
}
