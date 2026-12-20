using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Notifications;
using Xunit;

namespace Dockhaven.Tests;

[Collection("UiText")]
public class QuietModeTests
{
    private static readonly DateTime Noon = new(2026, 12, 20, 12, 0, 0);

    [Fact]
    public void QuietByHandByScheduleOrFullScreen()
    {
        var plain = new WidgetSettings();
        Assert.False(QuietMode.IsQuiet(plain, Noon, fullScreen: false));
        Assert.True(QuietMode.IsQuiet(plain, Noon, fullScreen: true));
        Assert.False(QuietMode.IsChosen(plain, Noon));   // full screen alone never shows the island's moon
        Assert.True(QuietMode.IsChosen(plain with { QuietMode = true }, Noon));
        var night = plain with { QuietSchedule = true, QuietFrom = "22:00", QuietTo = "07:00" };
        Assert.True(QuietMode.IsChosen(night, Noon.Date.AddHours(23)));
        Assert.True(QuietMode.IsChosen(night, Noon.Date.AddHours(6)));
        Assert.False(QuietMode.IsChosen(night, Noon));
        Assert.False(QuietMode.IsChosen(night with { QuietSchedule = false }, Noon.Date.AddHours(23)));
    }

    [Fact]
    public void HiddenTextLeavesOnlyTheAppName()
    {
        var notification = new AppNotification(1, "app", "Anna", "See you at 8", Noon, null, false, null);
        Assert.Same(notification, QuietMode.Redact(notification, hideText: false));
        var hidden = QuietMode.Redact(notification, hideText: true);
        Assert.Equal("", hidden.Body);
        Assert.DoesNotContain("Anna", hidden.Title);
        Assert.Equal("Messages. Anna. See you at 8", QuietMode.Spoken("Messages", notification));
        Assert.DoesNotContain("See you", QuietMode.Spoken("Messages", hidden));
    }

    [Fact]
    public void OldSettingsLoadWithBannersFullAndQuietOff()
    {
        var old = System.Text.Json.JsonSerializer.Deserialize<WidgetSettings>("{\"NotificationBanners\":true}")!;
        Assert.Equal(("full", false, false, false), (old.NotificationStyle, old.QuietMode, old.QuietSchedule, old.HideNotificationText));
        Assert.Equal("full", QuietMode.CleanStyle("weird"));
        Assert.Equal("line", QuietMode.CleanStyle("line"));
    }
}
