using Dockhaven.Widgets;

namespace Dockhaven.Tests;

public class NotificationBadgeTests
{
    [Theory]
    [InlineData(1, "1")]
    [InlineData(9, "9")]
    [InlineData(10, "10")]
    [InlineData(37, "37")]
    [InlineData(99, "99")]
    [InlineData(100, "99+")]
    public void ShowsTheRealCountUpTo99(int unread, string expected) => Assert.Equal(expected, NotificationList.BadgeText(unread));
}

public class NotificationCountForAppTests
{
    private static Dockhaven.Services.Notifications.AppNotification N(long id, string app) =>
        new(id, app, "t", "b", DateTime.Now, null, false, null);

    [Fact]
    public void CountsOnlyTheNotificationsOfThatApp()
    {
        var all = new[] { N(1, "Chrome"), N(2, "Chrome"), N(3, "Discord"), N(4, @"C:\Apps\x.exe") };
        Assert.Equal(2, Dockhaven.Services.Notifications.NotificationFeed.CountFor(all, ["Chrome"], null));
        Assert.Equal(1, Dockhaven.Services.Notifications.NotificationFeed.CountFor(all, ["Discord", null], @"C:\Other\y.exe"));
        Assert.Equal(1, Dockhaven.Services.Notifications.NotificationFeed.CountFor(all, [], @"c:\apps\X.EXE"));
    }

    [Fact]
    public void AppIdsAreMatchedWithoutCaseAndEachNotificationCountsOnce()
    {
        var all = new[] { N(1, "Microsoft.Calc_8wekyb3d8bbwe!App"), N(2, "Microsoft.Calc_8wekyb3d8bbwe!App") };
        Assert.Equal(2, Dockhaven.Services.Notifications.NotificationFeed.CountFor(all, ["microsoft.calc_8wekyb3d8bbwe!app", "MICROSOFT.CALC_8WEKYB3D8BBWE!APP"], null));
    }

    [Fact]
    public void NothingToMatchGivesZero()
    {
        var all = new[] { N(1, "Chrome") };
        Assert.Equal(0, Dockhaven.Services.Notifications.NotificationFeed.CountFor(all, [], null));
        Assert.Equal(0, Dockhaven.Services.Notifications.NotificationFeed.CountFor(all, [null, ""], ""));
        Assert.Equal(0, Dockhaven.Services.Notifications.NotificationFeed.CountFor([], ["Chrome"], null));
    }

    [Fact]
    public void TheDotShowsOnlyForAFlashingWindowWithoutACountAndTheNameCarriesTheCount()
    {
        var app = new Dockhaven.Models.DockApp("Chat", @"C:\Apps\chat.exe") { HasNotification = true };
        Assert.True(app.ShowNotificationDot);
        Assert.StartsWith("Chat, ", app.AccessibleName); // a screen reader does not see the dot
        app.NotificationCount = 120;
        Assert.False(app.ShowNotificationDot);
        Assert.True(app.HasNotificationCount);
        Assert.Equal("99+", app.NotificationCountText);
        Assert.Contains("Chat, ", app.AccessibleName);
        app.NotificationCount = 0;
        Assert.True(app.ShowNotificationDot);
    }
}
