using Dockhaven.Services;

namespace Dockhaven.Models;

/// <summary>Settings of "Capture Studio". It has no switch: nothing runs until a command or a shortcut asks.</summary>
public sealed record CaptureSettings
{
    /// <summary>Where Save writes; null is Pictures\Dockhaven. It stays out of backups, as it names a folder of this PC.</summary>
    public string? SaveFolder { get; init; }

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public CaptureSettings Clean() => this with { SaveFolder = CaptureFile.Usable(SaveFolder) ? SaveFolder : null };
}
