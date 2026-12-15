using System.IO;

namespace Dockhaven.Services;

/// <summary>
/// Dockhaven's own animated wallpapers: ten WebGL scenes written for Dockhaven (no outside code, no network). Each is one fragment shader
/// (<c>Assets/Scenes/&lt;id&gt;.frag</c>) put into a small shared page that draws it at a capped resolution and 30 frames a second.
/// </summary>
internal static class Scenes
{
    internal static readonly string[] Ids = ["aurora", "ocean", "terrain", "synthwave", "tunnel", "galaxy", "nebula", "orbs", "crystal", "clouds"];
    internal static bool Exists(string id) => Ids.Contains(id, StringComparer.Ordinal);

    /// <summary>The page for a scene, or null for an id that is not one of ours.</summary>
    internal static string? Html(string id)
    {
        if (!Exists(id)) return null;
        var engine = Resource("scene-engine.html");
        var shader = Resource($"scene-{id}.frag");
        return engine is null || shader is null ? null : engine.Replace("/*SCENE*/", shader, StringComparison.Ordinal);
    }

    internal static string? Resource(string name)
    {
        using var stream = typeof(Scenes).Assembly.GetManifestResourceStream(name);
        if (stream is null) return null;
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
