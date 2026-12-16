using System.Text.Json;
using Dockhaven;
using Xunit;

namespace Dockhaven.Tests;

public class MonitorDockTests
{
    [Fact]
    public void AutoHideFollowsTheMainDockUnlessSet()
    {
        Assert.True(MonitorDock.EffectiveAutoHide(null, true));
        Assert.False(MonitorDock.EffectiveAutoHide(null, false));
        var own = new MonitorDock(Edge.Bottom, 42, [], false, false);
        Assert.False(MonitorDock.EffectiveAutoHide(own, true));
        Assert.True(MonitorDock.EffectiveAutoHide(own with { AutoHide = true }, false));
        Assert.True(MonitorDock.EffectiveAutoHide(own with { AutoHide = null }, true));
    }

    [Fact]
    public void ADockSavedBefore119LoadsAndKeepsFollowingTheMainDock()
    {
        var old = JsonSerializer.Deserialize<MonitorDock>("{\"Edge\":0,\"Size\":42,\"Pins\":[{\"Name\":\"A\",\"Target\":\"C:\\\\a.exe\"}],\"PinsOnly\":true}");
        Assert.NotNull(old);
        Assert.Null(old!.AutoHide);
        Assert.True(old.PinsOnly);
        Assert.Single(old.Pins);
    }
}
