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
    [ModuleInitializer]
    internal static void Isolate()
    {
        var folder = Path.Combine(Path.GetTempPath(), "Dockhaven-tests-" + Environment.ProcessId);
        Directory.CreateDirectory(folder);
        Environment.SetEnvironmentVariable(DataFolder.Variable, folder);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } };
    }
}

public class TestDataFolderTests
{
    [Fact]
    public void TestsNeverUseTheRealDataFolder()
    {
        var real = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dockhaven");
        Assert.True(DataFolder.IsOverridden);
        Assert.NotEqual(real, DataFolder.Root, StringComparer.OrdinalIgnoreCase);
        Assert.NotEqual(real, App.DataDirectory, StringComparer.OrdinalIgnoreCase);
    }
}
