using System.IO;

namespace Dockhaven.Files;

/// <summary>What the preview can do with a file, as far as its extension tells.</summary>
internal enum FileKind { Other, Text, Image, Pdf, Video, Audio }

internal static class FileKinds
{
    private static readonly Dictionary<string, FileKind> ByExtension = Build();

    private static Dictionary<string, FileKind> Build()
    {
        var map = new Dictionary<string, FileKind>(StringComparer.OrdinalIgnoreCase);
        void Add(FileKind kind, string list)
        {
            foreach (var extension in list.Split(' ')) map["." + extension] = kind;
        }
        Add(FileKind.Text, "cs csproj sln xaml js jsx ts tsx mjs cjs json py ipynb java kt kts go rs c h cpp hpp cc m mm swift rb php html htm css scss sass less vue svelte sql sh ps1 psm1 bat cmd yml yaml toml ini xml gradle lua dart r pl ex exs fs fsx vb md mdx editorconfig gitignore dockerfile txt log csv");
        Add(FileKind.Image, "png jpg jpeg gif bmp tif tiff ico webp");
        Add(FileKind.Pdf, "pdf");
        Add(FileKind.Video, "mp4 m4v mov wmv");
        Add(FileKind.Audio, "mp3 wav m4a aac wma flac");
        return map;
    }

    public static FileKind Of(string path) => ByExtension.GetValueOrDefault(Path.GetExtension(path));
}
