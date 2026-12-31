using System.IO;
using System.Runtime.CompilerServices;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>
/// The tests run on their own data folder. Before this, tests that saved settings wrote them into the real
/// %LOCALAPPDATA%\Dockhaven and changed the dock of whoever ran them.
/// </summary>
internal static class TestDataFolder
{
    /// <summary>The settings files a test could overwrite by mistake. The dock's own logs are left out: a running dock writes those all the time.</summary>
    private static readonly string[] Guarded = ["settings.json", "feature-settings.json", "desktop-widgets.json", "launchpad.json",
        "hidden-apps.json", "app-categories.json", "wallpaper-library.json"];

    internal static string RealFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dockhaven");

    private static readonly string Before = Fingerprint(RealFolder);

    /// <summary>
    /// The owner's real dock writes these same files when its settings change, so a changed file proves a test leak only when no dock
    /// runs on this PC. With a dock running the comparison is skipped (and says so) instead of failing at random.
    /// </summary>
    internal static bool RealDockRunning => System.Diagnostics.Process.GetProcessesByName("Dockhaven").Length > 0;

    private static readonly bool DockRanAtStart = RealDockRunning;

    /// <summary>One line per guarded file: its name and a hash of its bytes (missing files say so). Different before and after means something wrote there.</summary>
    internal static string Fingerprint(string folder) => string.Join("|", Guarded.Select(name =>
    {
        var path = Path.Combine(folder, name);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return name + "=" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return name + "=missing"; }
    }));

    [ModuleInitializer]
    internal static void Isolate()
    {
        var folder = Path.Combine(Path.GetTempPath(), "Dockhaven-tests-" + Environment.ProcessId);
        Directory.CreateDirectory(folder);
        Environment.SetEnvironmentVariable(DataFolder.Variable, folder);
        _ = Before; // taken now, before any test ran
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            // A test run that changed the real settings must not end green, whatever test did it.
            if (DockRanAtStart || RealDockRunning)
                Console.Error.WriteLine("Dockhaven test run: a dock is running on this PC, so the real settings files were not compared.");
            else if (Fingerprint(RealFolder) != Before)
            {
                Console.Error.WriteLine("DOCKHAVEN TEST RUN CHANGED THE REAL SETTINGS in " + RealFolder + ". A test or the code under test bypassed DataFolder.");
                Environment.ExitCode = 1;   // not verified to change the verdict of "dotnet test"; the message above and the test below are the evidence
            }
        };
    }
}

public class TestDataFolderTests
{
    [Fact]
    public void TestsNeverUseTheRealDataFolder()
    {
        var real = TestDataFolder.RealFolder;
        Assert.True(DataFolder.IsOverridden);
        Assert.NotEqual(real, DataFolder.Root, StringComparer.OrdinalIgnoreCase);
        Assert.NotEqual(real, App.DataDirectory, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheRealSettingsFilesAreUntouchedSoFar()
    {
        // With the owner's dock running its own writes would look like a leak: compare only when no dock runs.
        if (TestDataFolder.RealDockRunning) return;
        Assert.Equal(TestDataFolderBefore(), TestDataFolder.Fingerprint(TestDataFolder.RealFolder));
    }

    // The fingerprint taken before any test ran (read through reflection so the field can stay private).
    private static string TestDataFolderBefore() =>
        (string)typeof(TestDataFolder).GetField("Before", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;

    [Fact]
    public void FingerprintSeesAWrite()
    {
        var folder = Path.Combine(Path.GetTempPath(), "dh-fingerprint-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var empty = TestDataFolder.Fingerprint(folder);
            File.WriteAllText(Path.Combine(folder, "settings.json"), "{}");
            var written = TestDataFolder.Fingerprint(folder);
            Assert.NotEqual(empty, written);
            File.WriteAllText(Path.Combine(folder, "settings.json"), "{\"Size\":50}");
            Assert.NotEqual(written, TestDataFolder.Fingerprint(folder));
        }
        finally { Directory.Delete(folder, true); }
    }

    /// <summary>
    /// Code that builds its own path to %LOCALAPPDATA% would bypass the guard above. Only these files may do that, each for a stated reason;
    /// a new file that does must go through DataFolder instead (or be added here on purpose).
    /// </summary>
    [Fact]
    public void OnlyKnownFilesReadTheLocalAppDataFolderDirectly()
    {
        var allowed = new[]
        {
            @"Services\DataFolder.cs",                          // the one place that decides
            @"Recovery\Recovery.cs",                            // a separate helper program that reads the real folder on purpose
            @"Services\Notifications\NotificationFeed.cs",       // Windows' own notification database, read only
            @"Services\PowerToys.cs",                            // PowerToys' own settings, read only
            @"Services\LeftoverScan.cs",                         // where other programs' leftovers are; Dockhaven's own folders are never listed
        };
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        var offenders = Directory.EnumerateFiles(root!, "*.cs", SearchOption.AllDirectories)
            .Select(file => (File: file, Relative: Path.GetRelativePath(root!, file)))
            .Where(item => !item.Relative.StartsWith(@"Tests\", StringComparison.OrdinalIgnoreCase)
                && !item.Relative.StartsWith(@"obj\", StringComparison.OrdinalIgnoreCase) && !item.Relative.StartsWith(@"bin\", StringComparison.OrdinalIgnoreCase)
                && !item.Relative.StartsWith(@".claude\", StringComparison.OrdinalIgnoreCase) && !item.Relative.StartsWith(@"artifacts\", StringComparison.OrdinalIgnoreCase))
            .Where(item => File.ReadAllText(item.File).Contains("SpecialFolder.LocalApplicationData", StringComparison.Ordinal))
            .Select(item => item.Relative)
            .Where(relative => !allowed.Contains(relative, StringComparer.OrdinalIgnoreCase))
            .ToList();
        Assert.True(offenders.Count == 0, "These files read %LOCALAPPDATA% without DataFolder: " + string.Join(", ", offenders));
    }
}
