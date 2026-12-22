using System.IO;

namespace Dockhaven.Services;

/// <summary>
/// Where Dockhaven keeps its files (settings, logs, caches). Normally %LOCALAPPDATA%\Dockhaven. The variable
/// DOCKHAVEN_DATA points it somewhere else: tests, the self-check and the performance probe use it so they can never
/// touch the settings of the dock you actually use. (Changing the LOCALAPPDATA variable does not do this: .NET reads
/// the Windows known folder, not that variable.)
/// </summary>
internal static class DataFolder
{
    internal const string Variable = "DOCKHAVEN_DATA";

    internal static bool IsOverridden => Environment.GetEnvironmentVariable(Variable) is { Length: > 0 };
    internal static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static string DefaultRoot => Path.Combine(LocalAppData, "Dockhaven");

    internal static string Root => Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } custom
        ? custom
        : DefaultRoot;

    /// <summary>A throw-away folder for one self-check run.</summary>
    internal static string NewTemporary() => Path.Combine(Path.GetTempPath(), $"Dockhaven-check-{Environment.ProcessId}");
}
