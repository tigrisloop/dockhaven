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
