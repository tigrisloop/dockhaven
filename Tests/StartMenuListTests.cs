using Xunit;

namespace Dockhaven.Tests;

public class StartMenuListTests
{
    [Theory]
    [InlineData(" calculator", "C")]
    [InlineData("7-Zip", "#")]
    [InlineData("إعدادات", "إ")]
    [InlineData("", "#")]
    public void AppListSectionsFollowTheFirstLetter(string app, string letter)
    {
        Assert.Equal(letter, StartMenuWindow.AppLetter(app));
    }
}
