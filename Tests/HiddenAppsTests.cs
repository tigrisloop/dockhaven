using System.IO;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class HiddenAppsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dockhaven-hidden-" + Guid.NewGuid().ToString("N"));
    private string Store => Path.Combine(_folder, "hidden.json");

    [Fact]
    public void HidesAndRestoresOnlyTheChosenIdentityAcrossReloads()
    {
        var apps = new HiddenApps(Store);
        Assert.True(apps.Set("App!one", true));
        Assert.True(apps.Set("App!two", true));
        apps = new HiddenApps(Store);
        Assert.True(apps.Contains("app!ONE"));
        Assert.True(apps.Set("app!ONE", false));
        Assert.Equal(["App!two"], new HiddenApps(Store).Ids);
    }

    [Fact]
    public void CorruptDataOpensEmptyAndCanBeReplaced()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Store, "invalid");
        var apps = new HiddenApps(Store);
        Assert.False(apps.Any);
        Assert.True(apps.Set("id", true));
        Assert.True(new HiddenApps(Store).Contains("id"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }
}
