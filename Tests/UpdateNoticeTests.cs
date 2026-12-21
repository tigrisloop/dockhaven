using Xunit;

namespace Dockhaven.Tests;

public class UpdateNoticeTests
{
    [Fact]
    public void Defaults_notify_on_and_autoinstall_off()
    {
        var prefs = new Preferences();
        Assert.True(prefs.UpdateNotify);
        Assert.False(prefs.AutoUpdate);   // the installer is unsigned: a new release is announced, installing it is the person's choice
    }

    [Fact]
    public void Each_release_is_announced_once()
    {
        var prefs = new Preferences();
        Assert.True(App.ShouldAnnounce(prefs, "1.2.0"));
        prefs.NotifiedUpdate = "1.2.0";
        Assert.False(App.ShouldAnnounce(prefs, "1.2.0"));
        Assert.True(App.ShouldAnnounce(prefs, "1.3.0"));
    }

    [Fact]
    public void Notifications_can_be_turned_off()
    {
        Assert.False(App.ShouldAnnounce(new Preferences { UpdateNotify = false }, "1.2.0"));
    }
}
